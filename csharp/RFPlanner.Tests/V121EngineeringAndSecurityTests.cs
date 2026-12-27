using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RFPlanner.Core.Models;
using RFPlanner.Core.Services;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

/// <summary>
/// V1.2.1 engineering, security, and reliability regression tests:
/// - Per-kind extension allowlist for library vault &amp; .rflib import (anti-RCE).
/// - Fail-closed SHA-256 updater verification, trusted redirect enforcement, and bounded stream reading.
/// - Atomic file write helpers leaving zero orphan temp files.
/// </summary>
internal static class V121EngineeringAndSecurityTests
{
    private static void RunTest(string name, Action test) => TestHarness.RunTest(name, test);
    private static void Assert(bool cond, string msg = "Assertion failed") => TestHarness.Assert(cond, msg);

    public static void RunAll()
    {
        RunTest("v121_security_rflib_and_asset_extension_allowlist", () =>
        {
            // 1. Extension allowlist contract
            Assert(LibraryAssetKind.S2p.IsAllowedExtension("lna.s2p"), ".s2p must be allowed for S2p");
            Assert(LibraryAssetKind.S2p.IsAllowedExtension("filter.S4P"), ".S4P (case-insensitive) must be allowed for S2p");
            Assert(!LibraryAssetKind.S2p.IsAllowedExtension("payload.exe"), ".exe must be blocked for S2p");
            Assert(!LibraryAssetKind.S2p.IsAllowedExtension("spec.pdf"), ".pdf must be blocked for S2p");

            Assert(LibraryAssetKind.DatasheetPdf.IsAllowedExtension("HMC8410.pdf"), ".pdf must be allowed for DatasheetPdf");
            Assert(!LibraryAssetKind.DatasheetPdf.IsAllowedExtension("HMC8410.pdf.exe"), "double-extension .exe must be blocked");
            Assert(!LibraryAssetKind.DatasheetPdf.IsAllowedExtension("run.bat"), ".bat must be blocked for DatasheetPdf");
            Assert(!LibraryAssetKind.DatasheetPdf.IsAllowedExtension("evil.lnk"), ".lnk must be blocked for DatasheetPdf");
            Assert(!LibraryAssetKind.DatasheetPdf.IsAllowedExtension("spec.pdf."), "trailing dot must be blocked");

            Assert(LibraryAssetKind.MatchingFile.IsAllowedExtension("match.png"), ".png must be allowed for MatchingFile");
            Assert(LibraryAssetKind.MatchingFile.IsAllowedExtension("match.txt"), ".txt must be allowed for MatchingFile");
            Assert(!LibraryAssetKind.MatchingFile.IsAllowedExtension("install.ps1"), ".ps1 must be blocked for MatchingFile");
            Assert(!LibraryAssetKind.MatchingFile.IsAllowedExtension("script.vbs"), ".vbs must be blocked for MatchingFile");
            Assert(!LibraryAssetKind.MatchingFile.IsAllowedExtension("dropper.hta"), ".hta must be blocked for MatchingFile");

            string dir = Path.Combine(Path.GetTempPath(), $"rfp_sec_ext_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(dir);
                var db = new LibraryDatabase(Path.Combine(dir, "lib.db"), dir);
                db.UpsertEntry(new LibraryEntry
                {
                    Id = "sec-comp-1",
                    Vendor = "TestVendor",
                    Stage = new Stage { Id = "s1", Kind = StageKind.Amplifier, PartNumber = "SEC-LNA-1", Name = "Sec LNA", GainDb = 20, NfDb = 1.5 }
                });

                // 2. AttachAssetFile must reject executable extensions before copying into vault
                string badExe = Path.Combine(dir, "malicious.exe");
                File.WriteAllText(badExe, "MZ-DUMMY");
                bool attachRejected = false;
                try { db.AttachAssetFile("sec-comp-1", LibraryAssetKind.DatasheetPdf, badExe); }
                catch (InvalidDataException) { attachRejected = true; }
                Assert(attachRejected, "AttachAssetFile must throw InvalidDataException for .exe");
                Assert(db.GetById("sec-comp-1")!.Assets.Count == 0, "Rejected attachment must not persist in DB");

                // 3. Crafted .rflib package carrying a .bat asset must fail and roll back atomically
                string badPkg = Path.Combine(dir, "malicious.rflib");
                var maliciousEntry = new LibraryEntry
                {
                    Id = "pkg-evil-1",
                    Vendor = "EvilVendor",
                    Stage = new Stage { Id = "e1", Kind = StageKind.Amplifier, PartNumber = "EVIL-1", Name = "Evil", GainDb = 10, NfDb = 2 },
                    Assets =
                    [
                        new LibraryAsset
                        {
                            Id = "ast-evil",
                            ComponentId = "pkg-evil-1",
                            Kind = LibraryAssetKind.MatchingFile,
                            Label = "Click me",
                            RelativePath = "assets/matching/EvilVendor/EVIL-1/payload.bat",
                            IsDefault = true
                        }
                    ]
                };
                using (var fs = File.Create(badPkg))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
                {
                    var mEntry = zip.CreateEntry("manifest.json");
                    using (var sw = new StreamWriter(mEntry.Open(), new UTF8Encoding(false)))
                        sw.Write(JsonSerializer.Serialize(new[] { maliciousEntry }, ProjectStorage.JsonOptions));
                    var aEntry = zip.CreateEntry("assets/matching/EvilVendor/EVIL-1/payload.bat");
                    using (var sw = new StreamWriter(aEntry.Open(), new UTF8Encoding(false)))
                        sw.Write("@echo pwned");
                }

                bool pkgRejected = false;
                try { db.ImportRflibPackage(badPkg); }
                catch (InvalidDataException) { pkgRejected = true; }
                Assert(pkgRejected, "ImportRflibPackage must reject .rflib with .bat asset");
                Assert(db.GetById("pkg-evil-1") == null, "Rejected .rflib must roll back component upsert");
                string? evilVaultPath = db.ResolveSafePath("assets/matching/EvilVendor/EVIL-1/payload.bat");
                Assert(evilVaultPath == null || !File.Exists(evilVaultPath), "Rejected .rflib must not extract disallowed files to vault");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("v121_updater_fail_closed_checksums_trusted_redirects_and_bounded_stream", () =>
        {
            byte[] payload = "MZ-TRUSTED-INSTALLER-V1.2.1-TEST"u8.ToArray();
            string sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            var exeAsset = new ReleaseAssetInfo(
                "RFPlanner_Setup_v1.2.1_win-x64.exe",
                "https://github.com/MingHu99/RFPlanner/releases/download/v1.2.1/RFPlanner_Setup_v1.2.1_win-x64.exe",
                payload.Length);
            var sumsAsset = new ReleaseAssetInfo(
                "SHA256SUMS.txt",
                "https://github.com/MingHu99/RFPlanner/releases/download/v1.2.1/SHA256SUMS.txt",
                128);

            string dir = Path.Combine(Path.GetTempPath(), $"rfp_upd_sec_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(dir);

                // 1. Missing SHA256SUMS.txt for .exe MUST fail closed
                using (var h = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }))
                {
                    var r = AppUpdateService.DownloadAndVerifyAsync(exeAsset, checksumsAsset: null, dir, null, default, h).GetAwaiter().GetResult();
                    Assert(!r.Success && !r.Sha256Verified, "EXE download without SHA256SUMS.txt must fail closed");
                    Assert(Directory.GetFiles(dir).Length == 0, "Failed download must leave no files");
                }

                // 2. SHA256SUMS.txt HTTP 500 MUST fail closed
                using (var h = new RoutingHandler(url =>
                    url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)
                        ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }))
                {
                    var r = AppUpdateService.DownloadAndVerifyAsync(exeAsset, sumsAsset, dir, null, default, h).GetAwaiter().GetResult();
                    Assert(!r.Success, "HTTP 500 on SHA256SUMS.txt must fail closed");
                }

                // 3. SHA256SUMS.txt omitting the target file MUST fail closed
                using (var h = new RoutingHandler(url =>
                    url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)
                        ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{sha}  OTHER_FILE.zip\n") }
                        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }))
                {
                    var r = AppUpdateService.DownloadAndVerifyAsync(exeAsset, sumsAsset, dir, null, default, h).GetAwaiter().GetResult();
                    Assert(!r.Success, "SHA256SUMS.txt missing target asset must fail closed");
                }

                // 4. Chunked oversized SHA256SUMS.txt (> 256 KB without Content-Length) MUST be aborted
                byte[] hugeSums = Encoding.UTF8.GetBytes(new string('a', 300 * 1024));
                using (var h = new RoutingHandler(url =>
                    url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)
                        ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new NoLengthStreamContent(hugeSums) }
                        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }))
                {
                    var r = AppUpdateService.DownloadAndVerifyAsync(exeAsset, sumsAsset, dir, null, default, h).GetAwaiter().GetResult();
                    Assert(!r.Success, "Oversized chunked SHA256SUMS.txt must be rejected");
                }

                // 5. Redirect to untrusted host MUST be blocked
                using (var h = new RoutingHandler(url =>
                {
                    if (url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{sha}  {exeAsset.Name}\n") };
                    var redir = new HttpResponseMessage(HttpStatusCode.Found);
                    redir.Headers.Location = new Uri("https://evil.example.com/setup.exe");
                    return redir;
                }))
                {
                    var r = AppUpdateService.DownloadAndVerifyAsync(exeAsset, sumsAsset, dir, null, default, h).GetAwaiter().GetResult();
                    Assert(!r.Success, "Redirect to untrusted host must be blocked");
                }

                // 6. Redirect to trusted GitHub CDN host MUST succeed and verify SHA-256
                string cdnUrl = "https://objects.githubusercontent.com/github-production-release-asset/setup.exe";
                using (var h = new RoutingHandler(url =>
                {
                    if (url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{sha}  {exeAsset.Name}\n") };
                    if (string.Equals(url, exeAsset.DownloadUrl, StringComparison.OrdinalIgnoreCase))
                    {
                        var redir = new HttpResponseMessage(HttpStatusCode.Found);
                        redir.Headers.Location = new Uri(cdnUrl);
                        return redir;
                    }
                    if (string.Equals(url, cdnUrl, StringComparison.OrdinalIgnoreCase))
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }))
                {
                    var r = AppUpdateService.DownloadAndVerifyAsync(exeAsset, sumsAsset, dir, null, default, h).GetAwaiter().GetResult();
                    Assert(r.Success && r.Sha256Verified && File.Exists(r.FilePath!), $"Trusted GitHub CDN redirect must succeed, err={r.ErrorMessage}");
                }
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        });

        RunTest("v121_atomic_file_write_helpers", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), $"rfp_atomic_{Guid.NewGuid():N}");
            try
            {
                string txtPath = Path.Combine(dir, "sub", "out.svg");
                WorkspacePaths.WriteAllTextAtomic(txtPath, "<svg>v1</svg>", new UTF8Encoding(false));
                WorkspacePaths.WriteAllTextAtomic(txtPath, "<svg>v2</svg>", new UTF8Encoding(false));
                Assert(File.ReadAllText(txtPath) == "<svg>v2</svg>", "WriteAllTextAtomic must cleanly overwrite target");

                string binPath = Path.Combine(dir, "sub", "out.png");
                byte[] b2 = [137, 80, 78, 71, 2];
                WorkspacePaths.WriteAllBytesAtomic(binPath, [1, 2, 3]);
                WorkspacePaths.WriteAllBytesAtomic(binPath, b2);
                Assert(File.ReadAllBytes(binPath).SequenceEqual(b2), "WriteAllBytesAtomic must cleanly overwrite target");

                Assert(Directory.GetFiles(Path.Combine(dir, "sub"), "*.tmp").Length == 0, "Atomic writes must not leave orphan .tmp files");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        });
    }

    private sealed class RoutingHandler(Func<string, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(responder(request.RequestUri?.AbsoluteUri ?? ""));
    }

    private sealed class NoLengthStreamContent(byte[] data) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(data, 0, data.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }
}
