using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Services;

public sealed record ReleaseAssetInfo(string Name, string DownloadUrl, long SizeBytes);

public sealed record AppUpdateInfo(
    string CurrentVersion,
    string LatestVersion,
    string TagName,
    string ReleaseName,
    DateTimeOffset? PublishedAtUtc,
    string ReleaseNotes,
    string HtmlUrl,
    bool IsUpdateAvailable,
    ReleaseAssetInfo? InstallerAsset,
    ReleaseAssetInfo? PortableAsset,
    ReleaseAssetInfo? ChecksumsAsset);

public sealed record AppUpdateCheckResult(
    bool Success,
    AppUpdateInfo? Update,
    string? ErrorMessage);

public sealed record AppUpdateDownloadResult(
    bool Success,
    string? FilePath,
    bool Sha256Verified,
    string? ExpectedSha256,
    string? ActualSha256,
    string? ErrorMessage);

/// <summary>
/// Checks GitHub Releases for newer RFPlanner versions, downloads installer/portable artifacts,
/// and verifies SHA-256 integrity against SHA256SUMS.txt before installation.
/// </summary>
public static class AppUpdateService
{
    public const string RepoOwner = "MingHu99";
    public const string RepoName = "RFPlanner";
    public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    public const string LatestReleaseWebUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";
    public const string ReleasesAtomUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases.atom";
    public const string ReleasesPageUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";
    private const long MaxDownloadBytes = 512L * 1024 * 1024;
    private const long MaxChecksumsBytes = 256L * 1024;
    private const long MaxMetadataBytes = 2L * 1024 * 1024;
    private const int MaxTrustedRedirects = 5;
    private static readonly long ProgressThrottleTicks = (long)(Stopwatch.Frequency * 0.08);

    private static readonly HashSet<string> TrustedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "api.github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com"
    };

    public static string GetCurrentAppVersion(Assembly? entryAssembly = null)
    {
        var asm = entryAssembly ?? Assembly.GetEntryAssembly() ?? typeof(AppUpdateService).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            string trimmed = (plusIdx >= 0 ? infoVer[..plusIdx] : infoVer).Trim();
            if (!string.IsNullOrWhiteSpace(trimmed)) return NormalizeVersionLabel(trimmed);
        }
        var v = asm.GetName().Version;
        return v != null ? $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}" : "1.0.0";
    }

    public static string NormalizeVersionLabel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        return s.Trim();
    }

    public static (Version Core, string PreRelease) ParseVersion(string? raw)
    {
        string norm = NormalizeVersionLabel(raw);
        if (string.IsNullOrWhiteSpace(norm)) return (new Version(0, 0, 0, 0), "");

        string pre = "";
        int dash = norm.IndexOf('-');
        if (dash >= 0)
        {
            pre = norm[(dash + 1)..].Trim();
            norm = norm[..dash].Trim();
        }

        string[] parts = norm.Split('.', StringSplitOptions.RemoveEmptyEntries);
        int major = parts.Length > 0 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m0) && m0 >= 0 ? m0 : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m1) && m1 >= 0 ? m1 : 0;
        int patch = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m2) && m2 >= 0 ? m2 : 0;
        int rev = parts.Length > 3 && int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m3) && m3 >= 0 ? m3 : 0;
        return (new Version(major, minor, patch, rev), pre);
    }

    /// <summary>Returns true strictly when <paramref name="latestRaw"/> is a newer semantic version than <paramref name="currentRaw"/>.</summary>
    public static bool IsNewerVersion(string? currentRaw, string? latestRaw)
    {
        var cur = ParseVersion(currentRaw);
        var lat = ParseVersion(latestRaw);
        int cmp = lat.Core.CompareTo(cur.Core);
        if (cmp != 0) return cmp > 0;

        // Same numeric core: stable (empty prerelease) > prerelease; otherwise ordinal compare.
        bool curPre = !string.IsNullOrEmpty(cur.PreRelease);
        bool latPre = !string.IsNullOrEmpty(lat.PreRelease);
        if (curPre != latPre) return curPre && !latPre;
        return string.Compare(lat.PreRelease, cur.PreRelease, StringComparison.OrdinalIgnoreCase) > 0;
    }

    public static bool IsTrustedGitHubUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        return TrustedHosts.Contains(uri.Host);
    }

    public static AppUpdateInfo ParseLatestReleaseJson(string json, string currentVersion)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Release response must be a JSON object.");

        string tagName = GetString(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tagName))
            throw new InvalidDataException("Release JSON is missing tag_name.");

        string releaseName = GetString(root, "name");
        if (string.IsNullOrWhiteSpace(releaseName)) releaseName = tagName;

        string body = GetString(root, "body");
        string htmlUrl = GetString(root, "html_url");
        if (!IsTrustedGitHubUrl(htmlUrl)) htmlUrl = ReleasesPageUrl;

        DateTimeOffset? published = null;
        string pubRaw = GetString(root, "published_at");
        if (!string.IsNullOrWhiteSpace(pubRaw) && DateTimeOffset.TryParse(pubRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
            published = dt;

        ReleaseAssetInfo? installer = null;
        ReleaseAssetInfo? portable = null;
        ReleaseAssetInfo? checksums = null;

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in assetsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                string name = GetString(item, "name").Trim();
                string url = GetString(item, "browser_download_url").Trim();
                long size = item.TryGetProperty("size", out var szEl) && szEl.TryGetInt64(out long sz) && sz >= 0 ? sz : 0;
                if (string.IsNullOrWhiteSpace(name) || !IsTrustedGitHubUrl(url)) continue;

                var info = new ReleaseAssetInfo(name, url, size);
                if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)
                    || (checksums == null && name.Contains("SHA256", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
                {
                    checksums = info;
                }
                else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    if (installer == null || name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                        installer = info;
                }
                else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    if (portable == null || name.Contains("Portable", StringComparison.OrdinalIgnoreCase))
                        portable = info;
                }
            }
        }

        string normCur = NormalizeVersionLabel(currentVersion);
        string normLatest = NormalizeVersionLabel(tagName);
        bool available = IsNewerVersion(normCur, normLatest);

        return new AppUpdateInfo(
            CurrentVersion: normCur,
            LatestVersion: normLatest,
            TagName: tagName,
            ReleaseName: releaseName,
            PublishedAtUtc: published,
            ReleaseNotes: body,
            HtmlUrl: htmlUrl,
            IsUpdateAvailable: available,
            InstallerAsset: installer,
            PortableAsset: portable,
            ChecksumsAsset: checksums);
    }

    /// <summary>Parses standard SHA256SUMS.txt lines ("&lt;64-hex&gt;  &lt;filename&gt;") and returns lowercase hex for <paramref name="fileName"/>.</summary>
    public static string? ParseSha256ForFile(string sumsContent, string fileName)
    {
        if (string.IsNullOrWhiteSpace(sumsContent) || string.IsNullOrWhiteSpace(fileName)) return null;
        string targetLeaf = Path.GetFileName(fileName.Trim());
        using var sr = new StringReader(sumsContent);
        string? line;
        while ((line = sr.ReadLine()) != null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length < 66 || trimmed.StartsWith('#')) continue;
            int splitIdx = trimmed.IndexOfAny([' ', '\t']);
            if (splitIdx != 64) continue;
            string hex = trimmed[..64];
            if (!IsHex64(hex)) continue;
            string rest = trimmed[(splitIdx + 1)..].Trim().TrimStart('*');
            string leaf = Path.GetFileName(rest.Replace('\\', '/'));
            if (string.Equals(leaf, targetLeaf, StringComparison.OrdinalIgnoreCase))
                return hex.ToLowerInvariant();
        }
        return null;
    }

    public static (bool Matches, string ActualHex) VerifyFileSha256(string filePath, string expectedHex)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] hash = SHA256.HashData(fs);
        string actual = Convert.ToHexString(hash).ToLowerInvariant();
        bool ok = string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
        return (ok, actual);
    }

    public static async Task<AppUpdateCheckResult> CheckForUpdateAsync(
        string? currentVersion = null,
        CancellationToken ct = default,
        HttpMessageHandler? handler = null,
        string? apiUrlOverride = null)
    {
        string curVer = string.IsNullOrWhiteSpace(currentVersion) ? GetCurrentAppVersion() : NormalizeVersionLabel(currentVersion);
        string url = string.IsNullOrWhiteSpace(apiUrlOverride) ? LatestReleaseApiUrl : apiUrlOverride;
        bool enforceTrusted = string.IsNullOrWhiteSpace(apiUrlOverride);

        using var http = CreateClient(curVer, handler, TimeSpan.FromSeconds(12), allowAutoRedirect: false);
        try
        {
            using var resp = await SendWithTrustedRedirectsAsync(
                http, url, HttpCompletionOption.ResponseHeadersRead, ct,
                req => req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json")),
                enforceTrustedHost: enforceTrusted).ConfigureAwait(false);

            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new AppUpdateCheckResult(false, null,
                    Pick("远程仓库尚未发布正式 Release 版本。", "No official release has been published in the remote repository yet."));
            }
            if (resp.StatusCode == HttpStatusCode.Forbidden
                || resp.StatusCode == HttpStatusCode.TooManyRequests
                || (int)resp.StatusCode >= 500)
            {
                // Unauthenticated api.github.com has a 60 req/hr per-IP limit (easily exhausted on shared VPN/proxy IPs).
                // Automatically fall back to GitHub Web endpoints (releases/latest redirect + releases.atom + expanded_assets),
                // which do not consume GitHub API quota.
                var fallback = await CheckForUpdateViaWebFallbackAsync(curVer, ct, handler).ConfigureAwait(false);
                if (fallback != null) return fallback;

                if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                {
                    return new AppUpdateCheckResult(false, null,
                        Pick("GitHub API 访问频率受限，且网页通道暂时不可用，请稍后再试或直接打开 Releases 页面。",
                             "GitHub API rate limit reached and web fallback was unavailable. Try again later or open the Releases page."));
                }
            }
            if (!resp.IsSuccessStatusCode)
            {
                return new AppUpdateCheckResult(false, null,
                    Pick($"检查更新失败（HTTP {(int)resp.StatusCode}）。", $"Update check failed (HTTP {(int)resp.StatusCode})."));
            }

            string json = await ReadBoundedStringAsync(resp.Content, MaxMetadataBytes, ct).ConfigureAwait(false);
            var info = ParseLatestReleaseJson(json, curVer);
            return new AppUpdateCheckResult(true, info, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new AppUpdateCheckResult(false, null, Pick("已取消检查更新。", "Update check canceled."));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new AppUpdateCheckResult(false, null,
                Pick("无法连接到 GitHub 远程仓库，请检查网络连接。", "Unable to reach GitHub. Please check your network connection."));
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult(false, null,
                Pick($"解析更新信息失败：{ex.Message}", $"Failed to parse release metadata: {ex.Message}"));
        }
    }

    public static async Task<AppUpdateDownloadResult> DownloadAndVerifyAsync(
        ReleaseAssetInfo asset,
        ReleaseAssetInfo? checksumsAsset,
        string destinationDir,
        IProgress<(long DownloadedBytes, long? TotalBytes)>? progress = null,
        CancellationToken ct = default,
        HttpMessageHandler? handler = null)
    {
        if (asset == null || !IsTrustedGitHubUrl(asset.DownloadUrl))
            return new AppUpdateDownloadResult(false, null, false, null, null, Pick("无效或不受信任的下载地址。", "Invalid or untrusted download URL."));

        string safeName = Path.GetFileName(asset.Name.Trim());
        if (string.IsNullOrWhiteSpace(safeName))
            return new AppUpdateDownloadResult(false, null, false, null, null, Pick("发布文件名无效。", "Invalid release asset filename."));

        Directory.CreateDirectory(destinationDir);
        string? finalPath = WorkspacePaths.ResolvePathUnderRoot(destinationDir, safeName);
        if (finalPath == null)
            return new AppUpdateDownloadResult(false, null, false, null, null, Pick("目标保存路径不安全。", "Unsafe target download path."));

        string partPath = $"{finalPath}.{Guid.NewGuid():N}.part";
        using var http = CreateClient(GetCurrentAppVersion(), handler, TimeSpan.FromMinutes(15), allowAutoRedirect: false);
        try
        {
            // Fail-closed SHA-256 verification policy:
            // - Executable installers (.exe) ALWAYS require a valid SHA256SUMS.txt entry.
            // - Whenever checksumsAsset is supplied, failure to fetch, parse, or locate the asset hash fails closed.
            bool requireChecksum = safeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || checksumsAsset != null;
            if (requireChecksum && (checksumsAsset == null || !IsTrustedGitHubUrl(checksumsAsset.DownloadUrl)))
            {
                return new AppUpdateDownloadResult(false, null, false, null, null,
                    Pick("发布版本缺少受信任的 SHA256SUMS.txt 校验清单，已拒绝自动下载安装。请前往 GitHub Releases 页面手动验证。",
                         "Release is missing a trusted SHA256SUMS.txt manifest. Automatic download was refused for safety; please verify manually on GitHub Releases."));
            }

            string? expectedSha = null;
            if (checksumsAsset != null)
            {
                using var sumResp = await SendWithTrustedRedirectsAsync(
                    http, checksumsAsset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!sumResp.IsSuccessStatusCode)
                {
                    return new AppUpdateDownloadResult(false, null, false, null, null,
                        Pick($"无法下载 SHA256SUMS.txt 校验清单（HTTP {(int)sumResp.StatusCode}），已中止更新。",
                             $"Failed to download SHA256SUMS.txt manifest (HTTP {(int)sumResp.StatusCode}). Update aborted for safety."));
                }

                long? sumLen = sumResp.Content.Headers.ContentLength;
                if (sumLen.HasValue && sumLen.Value > MaxChecksumsBytes)
                {
                    return new AppUpdateDownloadResult(false, null, false, null, null,
                        Pick("SHA256SUMS.txt 体积超出安全限制，已中止更新。",
                             "SHA256SUMS.txt exceeds the safety size limit. Update aborted."));
                }

                string sumText = await ReadBoundedStringAsync(sumResp.Content, MaxChecksumsBytes, ct).ConfigureAwait(false);
                expectedSha = ParseSha256ForFile(sumText, safeName);
                if (string.IsNullOrEmpty(expectedSha))
                {
                    return new AppUpdateDownloadResult(false, null, false, null, null,
                        Pick($"校验清单中未找到 {safeName} 对应的 SHA-256 记录，已中止更新。",
                             $"No SHA-256 entry found for {safeName} in SHA256SUMS.txt. Update aborted for safety."));
                }
            }

            using (var resp = await SendWithTrustedRedirectsAsync(
                http, asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode)
                {
                    return new AppUpdateDownloadResult(false, null, false, expectedSha, null,
                        Pick($"下载失败（HTTP {(int)resp.StatusCode}）。", $"Download failed (HTTP {(int)resp.StatusCode})."));
                }

                long? totalBytes = resp.Content.Headers.ContentLength ?? (asset.SizeBytes > 0 ? asset.SizeBytes : null);
                if (totalBytes.HasValue && totalBytes.Value > MaxDownloadBytes)
                {
                    return new AppUpdateDownloadResult(false, null, false, expectedSha, null,
                        Pick("安装包体积超出安全限制。", "Update package exceeds safety size limit."));
                }

                await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                byte[] buf = new byte[81920];
                long downloaded = 0;
                long lastReportTick = 0;
                int read;
                while ((read = await netStream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    downloaded += read;
                    if (downloaded > MaxDownloadBytes)
                        throw new InvalidDataException("Download exceeded max size limit.");
                    await fs.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                    if (progress != null)
                    {
                        long nowTick = Stopwatch.GetTimestamp();
                        if (lastReportTick == 0 || nowTick - lastReportTick >= ProgressThrottleTicks)
                        {
                            lastReportTick = nowTick;
                            progress.Report((downloaded, totalBytes));
                        }
                    }
                }
                progress?.Report((downloaded, totalBytes));
            }

            string? actualSha = null;
            bool shaVerified = false;
            if (!string.IsNullOrEmpty(expectedSha))
            {
                (shaVerified, actualSha) = VerifyFileSha256(partPath, expectedSha);
                if (!shaVerified)
                {
                    TryDelete(partPath);
                    return new AppUpdateDownloadResult(false, null, false, expectedSha, actualSha,
                        Pick("SHA-256 校验失败，已自动删除损坏的安装文件。", "SHA-256 checksum mismatch. The downloaded file was deleted for safety."));
                }
            }
            else if (requireChecksum)
            {
                TryDelete(partPath);
                return new AppUpdateDownloadResult(false, null, false, null, null,
                    Pick("缺少有效 SHA-256 校验值，已删除未验证文件。", "Missing valid SHA-256 checksum. Unverified file deleted."));
            }

            File.Move(partPath, finalPath, overwrite: true);
            return new AppUpdateDownloadResult(true, finalPath, shaVerified, expectedSha, actualSha, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDelete(partPath);
            return new AppUpdateDownloadResult(false, null, false, null, null, Pick("已取消下载。", "Download canceled."));
        }
        catch (Exception ex)
        {
            TryDelete(partPath);
            return new AppUpdateDownloadResult(false, null, false, null, null,
                Pick($"下载更新失败：{ex.Message}", $"Update download failed: {ex.Message}"));
        }
    }

    private static async Task<AppUpdateCheckResult?> CheckForUpdateViaWebFallbackAsync(
        string currentVersion, CancellationToken ct, HttpMessageHandler? handler)
    {
        try
        {
            HttpMessageHandler? noRedirectOwned = null;
            HttpClient redirectClient;
            if (handler != null)
            {
                redirectClient = CreateClient(currentVersion, handler, TimeSpan.FromSeconds(12));
            }
            else
            {
                noRedirectOwned = new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All };
                redirectClient = CreateClient(currentVersion, noRedirectOwned, TimeSpan.FromSeconds(12));
            }

            string? tagName;
            string htmlUrl;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseWebUrl);
                using var resp = await redirectClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

                string? targetUrl = null;
                if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location != null)
                {
                    targetUrl = resp.Headers.Location.IsAbsoluteUri
                        ? resp.Headers.Location.ToString()
                        : new Uri(new Uri(LatestReleaseWebUrl), resp.Headers.Location).ToString();
                }
                else if (resp.IsSuccessStatusCode && resp.RequestMessage?.RequestUri != null)
                {
                    targetUrl = resp.RequestMessage.RequestUri.ToString();
                }
                else
                {
                    return null;
                }

                tagName = ExtractReleaseTagFromUrl(targetUrl);
                if (string.IsNullOrWhiteSpace(tagName))
                {
                    // Redirected to /releases without /tag/<tag> => repository has no published releases yet.
                    if (targetUrl.TrimEnd('/').EndsWith("/releases", StringComparison.OrdinalIgnoreCase))
                    {
                        return new AppUpdateCheckResult(false, null,
                            Pick("远程仓库尚未发布正式 Release 版本。", "No official release has been published in the remote repository yet."));
                    }
                    return null;
                }

                htmlUrl = IsTrustedGitHubUrl(targetUrl)
                    ? targetUrl
                    : $"https://github.com/{RepoOwner}/{RepoName}/releases/tag/{Uri.EscapeDataString(tagName)}";
            }
            finally
            {
                redirectClient.Dispose();
                noRedirectOwned?.Dispose();
            }

            using var http = CreateClient(currentVersion, handler, TimeSpan.FromSeconds(12));
            string escapedTag = Uri.EscapeDataString(tagName);
            string expandedUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/expanded_assets/{escapedTag}";
            var atomTask = TryGetStringAsync(http, ReleasesAtomUrl, ct);
            var assetsTask = TryGetStringAsync(http, expandedUrl, ct);
            await Task.WhenAll(atomTask, assetsTask).ConfigureAwait(false);

            var (releaseName, publishedAt, releaseNotes) = ParseAtomReleaseForTag(atomTask.Result, tagName);
            var (installer, portable, checksums) = ParseExpandedAssetsHtml(assetsTask.Result, tagName);

            // Secondary asset discovery via SHA256SUMS.txt if expanded_assets markup changes or fails
            if (installer == null && portable == null)
            {
                string sumsUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{escapedTag}/SHA256SUMS.txt";
                string? sumsText = await TryGetStringAsync(http, sumsUrl, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(sumsText))
                {
                    (installer, portable, checksums) = ParseAssetsFromChecksumsManifest(sumsText, tagName, sumsUrl);
                }
            }

            string normCur = NormalizeVersionLabel(currentVersion);
            string normLatest = NormalizeVersionLabel(tagName);
            var info = new AppUpdateInfo(
                CurrentVersion: normCur,
                LatestVersion: normLatest,
                TagName: tagName,
                ReleaseName: string.IsNullOrWhiteSpace(releaseName) ? tagName : releaseName,
                PublishedAtUtc: publishedAt,
                ReleaseNotes: releaseNotes,
                HtmlUrl: htmlUrl,
                IsUpdateAvailable: IsNewerVersion(normCur, normLatest),
                InstallerAsset: installer,
                PortableAsset: portable,
                ChecksumsAsset: checksums);

            return new AppUpdateCheckResult(true, info, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new AppUpdateCheckResult(false, null, Pick("已取消检查更新。", "Update check canceled."));
        }
        catch
        {
            return null;
        }
    }

    internal static string? ExtractReleaseTagFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        const string marker = "/releases/tag/";
        int idx = uri.AbsolutePath.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        string raw = uri.AbsolutePath[(idx + marker.Length)..].Trim('/');
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return Uri.UnescapeDataString(raw);
    }

    internal static (string ReleaseName, DateTimeOffset? PublishedAtUtc, string ReleaseNotes) ParseAtomReleaseForTag(string? atomXml, string tagName)
    {
        if (string.IsNullOrWhiteSpace(atomXml)) return (tagName, null, "");
        try
        {
            XNamespace atom = "http://www.w3.org/2005/Atom";
            var doc = XDocument.Parse(atomXml);
            string tagSuffix = $"/releases/tag/{tagName}";
            string idSuffix = $"/{tagName}";

            XElement? match = null;
            foreach (var entry in doc.Root?.Elements(atom + "entry") ?? [])
            {
                string href = entry.Element(atom + "link")?.Attribute("href")?.Value ?? "";
                string id = entry.Element(atom + "id")?.Value ?? "";
                if (href.EndsWith(tagSuffix, StringComparison.OrdinalIgnoreCase)
                    || id.EndsWith(idSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    match = entry;
                    break;
                }
            }
            if (match == null) return (tagName, null, "");

            string title = (match.Element(atom + "title")?.Value ?? "").Trim();
            DateTimeOffset? updated = null;
            string updRaw = (match.Element(atom + "updated")?.Value ?? "").Trim();
            if (DateTimeOffset.TryParse(updRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
                updated = dt;

            string contentHtml = match.Element(atom + "content")?.Value ?? "";
            string notes = ConvertReleaseHtmlToPlainText(contentHtml);
            return (string.IsNullOrWhiteSpace(title) ? tagName : title, updated, notes);
        }
        catch
        {
            return (tagName, null, "");
        }
    }

    internal static (ReleaseAssetInfo? Installer, ReleaseAssetInfo? Portable, ReleaseAssetInfo? Checksums) ParseExpandedAssetsHtml(string? html, string tagName)
    {
        if (string.IsNullOrWhiteSpace(html) || string.IsNullOrWhiteSpace(tagName))
            return (null, null, null);

        string prefix = $"/{RepoOwner}/{RepoName}/releases/download/{Uri.EscapeDataString(tagName)}/";
        string rawPrefix = $"/{RepoOwner}/{RepoName}/releases/download/{tagName}/";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ReleaseAssetInfo? installer = null, portable = null, checksums = null;

        foreach (Match m in Regex.Matches(html, @"href\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase))
        {
            string href = WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
            bool matchesPrefix = href.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                 || href.StartsWith(rawPrefix, StringComparison.OrdinalIgnoreCase);
            if (!matchesPrefix) continue;

            string fullUrl = $"https://github.com{href}";
            if (!IsTrustedGitHubUrl(fullUrl) || !seen.Add(fullUrl)) continue;

            string leaf = Uri.UnescapeDataString(Path.GetFileName(href.Split('?')[0]));
            if (string.IsNullOrWhiteSpace(leaf)) continue;
            ClassifyAsset(new ReleaseAssetInfo(leaf, fullUrl, 0), ref installer, ref portable, ref checksums);
        }
        return (installer, portable, checksums);
    }

    private static (ReleaseAssetInfo? Installer, ReleaseAssetInfo? Portable, ReleaseAssetInfo? Checksums) ParseAssetsFromChecksumsManifest(
        string sumsContent, string tagName, string sumsUrl)
    {
        ReleaseAssetInfo? installer = null, portable = null;
        ReleaseAssetInfo? checksums = IsTrustedGitHubUrl(sumsUrl) ? new ReleaseAssetInfo("SHA256SUMS.txt", sumsUrl, sumsContent.Length) : null;
        string escapedTag = Uri.EscapeDataString(tagName);
        using var sr = new StringReader(sumsContent);
        string? line;
        while ((line = sr.ReadLine()) != null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length < 66 || trimmed.StartsWith('#')) continue;
            int splitIdx = trimmed.IndexOfAny([' ', '\t']);
            if (splitIdx != 64 || !IsHex64(trimmed[..64])) continue;
            string leaf = Path.GetFileName(trimmed[(splitIdx + 1)..].Trim().TrimStart('*').Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(leaf)) continue;
            string dlUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{escapedTag}/{Uri.EscapeDataString(leaf)}";
            if (!IsTrustedGitHubUrl(dlUrl)) continue;
            ClassifyAsset(new ReleaseAssetInfo(leaf, dlUrl, 0), ref installer, ref portable, ref checksums);
        }
        return (installer, portable, checksums);
    }

    private static void ClassifyAsset(ReleaseAssetInfo info, ref ReleaseAssetInfo? installer, ref ReleaseAssetInfo? portable, ref ReleaseAssetInfo? checksums)
    {
        string name = info.Name;
        if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)
            || (checksums == null && name.Contains("SHA256", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
        {
            checksums = info;
        }
        else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            if (installer == null || name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                installer = info;
        }
        else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            if (portable == null || name.Contains("Portable", StringComparison.OrdinalIgnoreCase))
                portable = info;
        }
    }

    internal static string ConvertReleaseHtmlToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        string s = Regex.Replace(html, @"<svg\b[^>]*>[\s\S]*?</svg>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<li\b[^>]*>", "• ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"</(p|div|li|h[1-6]|tr|blockquote|pre)>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<[^>]+>", "");
        s = WebUtility.HtmlDecode(s).Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = s.Split('\n').Select(l => l.TrimEnd()).ToList();
        var sb = new StringBuilder();
        int blankRun = 0;
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                blankRun++;
                if (blankRun == 1 && sb.Length > 0) sb.AppendLine();
            }
            else
            {
                blankRun = 0;
                sb.AppendLine(line);
            }
        }
        return sb.ToString().Trim();
    }

    private static async Task<string?> TryGetStringAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var resp = await SendWithTrustedRedirectsAsync(http, url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            long? len = resp.Content.Headers.ContentLength;
            if (len.HasValue && len.Value > MaxMetadataBytes) return null;
            return await ReadBoundedStringAsync(resp.Content, MaxMetadataBytes, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<HttpResponseMessage> SendWithTrustedRedirectsAsync(
        HttpClient http,
        string initialUrl,
        HttpCompletionOption completionOption,
        CancellationToken ct,
        Action<HttpRequestMessage>? configure = null,
        bool enforceTrustedHost = true)
    {
        string currentUrl = initialUrl;
        for (int hop = 0; hop <= MaxTrustedRedirects; hop++)
        {
            if (enforceTrustedHost && !IsTrustedGitHubUrl(currentUrl))
                throw new InvalidDataException(Pick("目标地址不在受信任的 GitHub 域名范围内。", "Target URL is outside trusted GitHub hosts."));

            using var req = new HttpRequestMessage(HttpMethod.Get, currentUrl);
            configure?.Invoke(req);
            var resp = await http.SendAsync(req, completionOption, ct).ConfigureAwait(false);

            bool isRedirect = resp.StatusCode is HttpStatusCode.MovedPermanently
                or HttpStatusCode.Found
                or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect
                or HttpStatusCode.PermanentRedirect;

            if (!isRedirect)
                return resp;

            Uri? loc = resp.Headers.Location;
            resp.Dispose();
            if (loc == null)
                throw new InvalidDataException(Pick("服务器返回了缺少 Location 的重定向。", "Server returned redirect without Location header."));
            if (hop == MaxTrustedRedirects)
                throw new InvalidDataException(Pick("重定向次数过多，已中止请求。", "Too many redirects; request aborted."));

            Uri nextUri = loc.IsAbsoluteUri ? loc : new Uri(new Uri(currentUrl), loc);
            if (!IsTrustedGitHubUrl(nextUri.AbsoluteUri))
                throw new InvalidDataException(Pick($"已阻止跳转到不受信任的重定向主机：{nextUri.Host}", $"Blocked redirect to untrusted host: {nextUri.Host}"));
            currentUrl = nextUri.AbsoluteUri;
        }

        throw new InvalidDataException("Too many redirects.");
    }

    private static async Task<string> ReadBoundedStringAsync(HttpContent content, long maxBytes, CancellationToken ct)
    {
        long? declared = content.Headers.ContentLength;
        if (declared.HasValue && declared.Value > maxBytes)
            throw new InvalidDataException($"Response length {declared.Value} exceeds limit {maxBytes} bytes.");

        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream(declared is > 0 and <= 65536 ? (int)declared.Value : 4096);
        byte[] buf = new byte[8192];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"Response body exceeded {maxBytes} bytes limit.");
            ms.Write(buf, 0, read);
        }
        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static HttpClient CreateClient(string currentVersion, HttpMessageHandler? handler, TimeSpan timeout, bool allowAutoRedirect = false)
    {
        HttpClient client;
        if (handler != null)
        {
            client = new HttpClient(handler, disposeHandler: false);
        }
        else
        {
            var owned = new SocketsHttpHandler
            {
                AllowAutoRedirect = allowAutoRedirect,
                AutomaticDecompression = DecompressionMethods.All
            };
            client = new HttpClient(owned, disposeHandler: true);
        }
        client.Timeout = timeout;
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RFPlanner", NormalizeVersionLabel(currentVersion)));
        return client;
    }

    private static string GetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : "";

    private static bool IsHex64(string s)
    {
        if (s.Length != 64) return false;
        foreach (char c in s)
        {
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }
        return true;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
