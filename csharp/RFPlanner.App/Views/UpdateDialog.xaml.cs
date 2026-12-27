using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Services;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class UpdateDialog : Window
{
    private readonly AppController _app;
    private readonly string _currentVersion;
    private AppUpdateInfo? _update;
    private CancellationTokenSource? _cts;
    private bool _isBusy;
    private bool _isClosed;

    public bool InstallingUpdateExitConfirmed { get; private set; }
    public event Action? PreferencesChanged;
    public event Action<string>? VersionSkipped;

    public UpdateDialog(AppController app, AppUpdateInfo? initialUpdate = null, string? currentVersionOverride = null)
    {
        _app = app;
        _currentVersion = string.IsNullOrWhiteSpace(currentVersionOverride)
            ? AppUpdateService.GetCurrentAppVersion()
            : AppUpdateService.NormalizeVersionLabel(currentVersionOverride);
        _update = initialUpdate;

        InitializeComponent();
        MicaBackdropHelper.ApplyModernDialogChrome(this);
        AutoCheckBox.IsChecked = _app.Preferences.AutoCheckUpdates;

        Closed += (_, _) =>
        {
            _isClosed = true;
            CancelActiveOp();
        };
        if (_update != null)
        {
            ApplyUpdateInfo(_update);
        }
        else
        {
            HeadlineText.Text = Loc.Get("Update.Checking");
            VersionMetaText.Text = Pick($"当前版本：v{_currentVersion}", $"Current version: v{_currentVersion}");
            ReleaseNotesBox.Text = Pick("正在从 GitHub 获取最新发布信息…", "Fetching latest release metadata from GitHub…");
            PrimaryActionBtn.IsEnabled = false;
            Loaded += async (_, _) =>
            {
                try { await RunCheckAsync(); }
                catch (Exception ex)
                {
                    if (!_isClosed)
                        ShowBanner(Pick($"检查更新异常：{ex.Message}", $"Update check error: {ex.Message}"), isError: true);
                }
            };
        }
    }

    private bool IsPortableEdition => WorkspacePaths.IsPortableMode();

    private ReleaseAssetInfo? SelectDownloadAsset(AppUpdateInfo info) =>
        IsPortableEdition
            ? (info.PortableAsset ?? info.InstallerAsset)
            : (info.InstallerAsset ?? info.PortableAsset);

    private async Task RunCheckAsync()
    {
        CancelActiveOp();
        _cts = new CancellationTokenSource();
        SetBusy(true, checking: true);
        HideBanner();
        HeadlineText.Text = Loc.Get("Update.Checking");
        VersionMetaText.Text = Pick($"当前版本：v{_currentVersion}", $"Current version: v{_currentVersion}");
        ReleaseNotesBox.Text = Pick("正在连接 GitHub Releases…", "Connecting to GitHub Releases…");

        var result = await AppUpdateService.CheckForUpdateAsync(_currentVersion, _cts.Token);
        if (_isClosed) return;
        SetBusy(false, checking: false);
        if (!IsLoaded && !IsVisible) return;

        if (!result.Success || result.Update == null)
        {
            _update = null;
            HeadlineText.Text = Pick("检查更新失败", "Update Check Failed");
            VersionMetaText.Text = Pick($"当前版本：v{_currentVersion}", $"Current version: v{_currentVersion}");
            AssetMetaText.Text = "";
            ShowBanner(result.ErrorMessage ?? Pick("检查更新失败。", "Update check failed."), isError: true);
            ReleaseNotesBox.Text = Pick(
                "请点击下方「重新检查」重试，或点击「GitHub 发布页」在浏览器中手动查看并下载最新版本。",
                "Click \"Check Again\" to retry, or open the GitHub Releases page in your browser to view and download the latest version.");
            PrimaryActionBtn.Content = Loc.Get("Update.RecheckBtn");
            PrimaryActionBtn.IsEnabled = true;
            SkipBtn.Visibility = Visibility.Collapsed;
            return;
        }

        _update = result.Update;
        ApplyUpdateInfo(_update);
    }

    internal void ApplyUpdateInfo(AppUpdateInfo info)
    {
        _update = info;
        HideBanner();
        ProgressPanel.Visibility = Visibility.Collapsed;

        string pubStr = info.PublishedAtUtc.HasValue
            ? info.PublishedAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "";
        string datePart = string.IsNullOrEmpty(pubStr) ? "" : $" · {pubStr}";
        VersionMetaText.Text = Pick(
            $"当前 v{info.CurrentVersion}  →  最新 v{info.LatestVersion}{datePart}",
            $"Current v{info.CurrentVersion}  →  Latest v{info.LatestVersion}{datePart}");

        string notes = string.IsNullOrWhiteSpace(info.ReleaseNotes)
            ? Pick("此版本未附带更新说明。", "No release notes provided for this version.")
            : info.ReleaseNotes.Trim();
        ReleaseNotesBox.Text = notes;

        var asset = SelectDownloadAsset(info);
        if (asset != null)
        {
            string sizeStr = asset.SizeBytes > 0 ? $" ({asset.SizeBytes / (1024.0 * 1024.0):F1} MB)" : "";
            string shaTag = info.ChecksumsAsset != null ? Pick(" · SHA-256 校验", " · SHA-256 verified") : "";
            AssetMetaText.Text = $"{asset.Name}{sizeStr}{shaTag}";
        }
        else
        {
            AssetMetaText.Text = "";
        }

        if (info.IsUpdateAvailable)
        {
            HeadlineText.Text = Pick($"发现新版本 v{info.LatestVersion}", $"Update Available: v{info.LatestVersion}");
            SkipBtn.Visibility = Visibility.Visible;
            PrimaryActionBtn.IsEnabled = true;
            if (asset != null && asset.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                PrimaryActionBtn.Content = Loc.Get("Update.DownloadInstallBtn");
            else if (asset != null)
                PrimaryActionBtn.Content = Loc.Get("Update.DownloadPortableBtn");
            else
                PrimaryActionBtn.Content = Loc.Get("Update.OpenGitHub");
        }
        else
        {
            HeadlineText.Text = Pick("当前已是最新版本", "RFPlanner is Up to Date");
            SkipBtn.Visibility = Visibility.Collapsed;
            PrimaryActionBtn.Content = Loc.Get("Update.RecheckBtn");
            PrimaryActionBtn.IsEnabled = true;
            ShowBanner(Pick($"当前版本 v{info.CurrentVersion} 已是最新（远程最新 v{info.LatestVersion}）。",
                $"You are running the latest version v{info.CurrentVersion} (remote latest v{info.LatestVersion})."), isError: false);
        }
    }

    private async void PrimaryAction_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_isBusy)
            {
                CancelActiveOp();
                return;
            }

            if (_update == null || !_update.IsUpdateAvailable)
            {
                await RunCheckAsync();
                return;
            }

            var asset = SelectDownloadAsset(_update);
            if (asset == null)
            {
                OpenUrlSafe(_update.HtmlUrl);
                return;
            }

            await DownloadAndLaunchAsync(asset, _update.ChecksumsAsset);
        }
        catch (Exception ex)
        {
            if (!_isClosed)
            {
                SetBusy(false, checking: false);
                ShowBanner(Pick($"更新操作异常：{ex.Message}", $"Update error: {ex.Message}"), isError: true);
                if (_update != null) ApplyPrimaryButtonLabel(_update);
            }
        }
    }

    private async Task DownloadAndLaunchAsync(ReleaseAssetInfo asset, ReleaseAssetInfo? checksumsAsset)
    {
        CancelActiveOp();
        _cts = new CancellationTokenSource();
        SetBusy(true, checking: false);
        HideBanner();
        ProgressPanel.Visibility = Visibility.Visible;
        DownloadProgressBar.IsIndeterminate = true;
        DownloadProgressBar.Value = 0;
        ProgressLabelText.Text = Pick($"正在下载 {asset.Name}…", $"Downloading {asset.Name}…");
        ProgressPctText.Text = "";
        PrimaryActionBtn.Content = Loc.Get("Update.CancelDownloadBtn");
        PrimaryActionBtn.IsEnabled = true;

        var prog = new Progress<(long DownloadedBytes, long? TotalBytes)>(p =>
        {
            if (_isClosed) return;
            double dlMb = p.DownloadedBytes / (1024.0 * 1024.0);
            if (p.TotalBytes is long tot && tot > 0)
            {
                double pct = Math.Clamp(p.DownloadedBytes * 100.0 / tot, 0.0, 100.0);
                DownloadProgressBar.IsIndeterminate = false;
                DownloadProgressBar.Value = pct;
                ProgressPctText.Text = $"{pct:F0}%";
                ProgressLabelText.Text = Pick(
                    $"正在下载 {asset.Name}（{dlMb:F1} / {tot / (1024.0 * 1024.0):F1} MB）…",
                    $"Downloading {asset.Name} ({dlMb:F1} / {tot / (1024.0 * 1024.0):F1} MB)…");
            }
            else
            {
                DownloadProgressBar.IsIndeterminate = true;
                ProgressLabelText.Text = Pick($"正在下载 {asset.Name}（{dlMb:F1} MB）…", $"Downloading {asset.Name} ({dlMb:F1} MB)…");
            }
        });

        string updatesDir = WorkspacePaths.UpdatesDir();
        var res = await AppUpdateService.DownloadAndVerifyAsync(asset, checksumsAsset, updatesDir, prog, _cts.Token);
        if (_isClosed) return;
        SetBusy(false, checking: false);

        if (!res.Success || string.IsNullOrEmpty(res.FilePath))
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            ShowBanner(res.ErrorMessage ?? Pick("下载失败。", "Download failed."), isError: true);
            if (_update != null) ApplyPrimaryButtonLabel(_update);
            return;
        }

        DownloadProgressBar.IsIndeterminate = false;
        DownloadProgressBar.Value = 100;
        ProgressPctText.Text = "100%";
        string verifyNote = res.Sha256Verified
            ? Pick("SHA-256 校验通过", "SHA-256 verified")
            : Pick("下载完成（未提供校验清单）", "Download complete (no checksum manifest)");

        if (res.FilePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            if (_app.IsDirty)
            {
                var confirm = ModernMessageDialog.Show(this,
                    Pick("安装包已下载并通过校验。当前工程有未保存修改，启动安装前将关闭 RFPlanner，是否继续？",
                        "The installer is downloaded and verified. You have unsaved project changes; RFPlanner will close to run the installer. Continue?"),
                    Loc.Get("Update.Title"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    primaryText: Pick("继续安装", "Install Now"),
                    secondaryText: Loc.Get("Common.Cancel"));
                if (confirm != MessageBoxResult.Yes)
                {
                    ShowBanner(Pick($"{verifyNote}，安装包已保存至：{res.FilePath}", $"{verifyNote}. Installer saved to: {res.FilePath}"), isError: false);
                    if (_update != null) ApplyPrimaryButtonLabel(_update);
                    return;
                }
            }

            try
            {
                Process.Start(new ProcessStartInfo(res.FilePath) { UseShellExecute = true });
                _app.SetStatus(Pick($"已启动新版本安装程序（{verifyNote}）", $"Launched updater ({verifyNote})"), StatusSeverity.Success);
                InstallingUpdateExitConfirmed = true;
                Close();
            }
            catch (Exception ex)
            {
                ShowBanner(Pick($"启动安装程序失败：{ex.Message}", $"Failed to launch installer: {ex.Message}"), isError: true);
                if (_update != null) ApplyPrimaryButtonLabel(_update);
            }
        }
        else
        {
            ShowBanner(Pick($"{verifyNote}，便携包已保存至：{res.FilePath}（已打开所在文件夹）",
                $"{verifyNote}. Portable archive saved to: {res.FilePath} (folder opened)."), isError: false);
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{res.FilePath}\"") { UseShellExecute = true });
            }
            catch { }
            if (_update != null) ApplyPrimaryButtonLabel(_update);
        }
    }

    private void ApplyPrimaryButtonLabel(AppUpdateInfo info)
    {
        var asset = SelectDownloadAsset(info);
        PrimaryActionBtn.Content = asset != null && asset.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Loc.Get("Update.DownloadInstallBtn")
            : asset != null
                ? Loc.Get("Update.DownloadPortableBtn")
                : Loc.Get("Update.OpenGitHub");
        PrimaryActionBtn.IsEnabled = true;
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_update == null) return;
        _app.Preferences.SkippedUpdateVersion = _update.LatestVersion;
        _app.Preferences.Save();
        VersionSkipped?.Invoke(_update.LatestVersion);
        _app.SetStatus(Pick($"已跳过版本 v{_update.LatestVersion}", $"Skipped version v{_update.LatestVersion}"), StatusSeverity.Info);
        _app.NotifyShellMeta();
        Close();
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        string url = _update != null && AppUpdateService.IsTrustedGitHubUrl(_update.HtmlUrl)
            ? _update.HtmlUrl
            : AppUpdateService.ReleasesPageUrl;
        OpenUrlSafe(url);
    }

    private void AutoCheck_Click(object sender, RoutedEventArgs e)
    {
        _app.Preferences.AutoCheckUpdates = AutoCheckBox.IsChecked == true;
        _app.Preferences.Save();
        PreferencesChanged?.Invoke();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        CancelActiveOp();
        Close();
    }

    private void SetBusy(bool busy, bool checking)
    {
        _isBusy = busy;
        SkipBtn.IsEnabled = !busy;
        OpenGitHubBtn.IsEnabled = !busy;
        if (checking) PrimaryActionBtn.IsEnabled = false;
    }

    private void CancelActiveOp()
    {
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
    }

    private void ShowBanner(string message, bool isError)
    {
        StatusBannerText.Text = message;
        StatusBannerText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, isError ? "DangerTextBrush" : "SuccessTextBrush");
        StatusBanner.SetResourceReference(Border.BackgroundProperty, isError ? "DangerSoftBrush" : "SuccessSoftBrush");
        StatusBanner.SetResourceReference(Border.BorderBrushProperty, isError ? "DangerBorderBrush" : "SuccessBorderBrush");
        StatusBanner.Visibility = Visibility.Visible;
    }

    private void HideBanner() => StatusBanner.Visibility = Visibility.Collapsed;

    private static void OpenUrlSafe(string url)
    {
        if (!AppUpdateService.IsTrustedGitHubUrl(url)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
