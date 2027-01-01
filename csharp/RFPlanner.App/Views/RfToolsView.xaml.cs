using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.Views;

/// <summary>
/// Dedicated sidebar RF Engineering Tools workbench combining:
/// 1) Planar Transmission Line / Microstrip Impedance Analysis &amp; Synthesis
/// 2) 8 Bidirectional RF Unit &amp; Link Engineering Calculators
/// 3) Lumped-element impedance matching
/// </summary>
public partial class RfToolsView : UserControl
{
    private readonly AppController _app;
    private bool _ready;
    private enum ToolsTab { TLine, Calculators, Matching }
    private ToolsTab _tab;
    private bool _calcSyncing;
    private double _powerZ0 = 50.0;
    private UiLanguage _lastLang = AppLanguage.Current;

    public RfToolsView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();
        InitTLineControls();
        SizeChanged += (_, _) => UpdateResponsiveToolsLayout();
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;

        _ready = true;
        SyncPowerFromDbm(30.0, null);
        SyncMatchFromVswr(1.5, null);
        UpdateFsplFromFreqDist(10.0, 10.0, null);
        UpdateNoiseCalc();
        UpdateAttCalc();
        UpdateIm3Calc();
        UpdateFriisCalc();
        UpdateWaveSkinCalc();
        RecomputeTLine();

        if (initialRefresh) Refresh();
    }

    private void OnThemeChanged(AppThemeMode _)
    {
        if (IsVisible) TlCrossSectionCanvas.InvalidateVisual();
        MatchChart.InvalidateVisual();
    }

    public void Refresh()
    {
        if (_lastLang != AppLanguage.Current)
        {
            _lastLang = AppLanguage.Current;
            TlStatusText.Visibility = Visibility.Collapsed;
            PopulateTLineCombos(preserveSelection: true);
            RefreshAllCalculators();
        }

        var segAct = (Style)FindResource("SegmentedBtnActive");
        var segNorm = (Style)FindResource("SegmentedBtn");
        TabTLineBtn.Style = _tab == ToolsTab.TLine ? segAct : segNorm;
        TabCalcBtn.Style = _tab == ToolsTab.Calculators ? segAct : segNorm;
        TabMatchBtn.Style = _tab == ToolsTab.Matching ? segAct : segNorm;
        TLinePanel.Visibility = _tab == ToolsTab.TLine ? Visibility.Visible : Visibility.Collapsed;
        CalcPanel.Visibility = _tab == ToolsTab.Calculators ? Visibility.Visible : Visibility.Collapsed;
        MatchPanel.Visibility = _tab == ToolsTab.Matching ? Visibility.Visible : Visibility.Collapsed;

        UpdateResponsiveToolsLayout();
        if (_tab == ToolsTab.TLine) RecomputeTLine();
        if (_tab == ToolsTab.Matching) RecomputeMatching();
    }

    private void UpdateResponsiveToolsLayout()
    {
        if (CalcCardsGrid != null && ActualWidth > 200)
        {
            int cols = ActualWidth >= 1240.0 ? 3 : 2;
            if (CalcCardsGrid.Columns != cols) CalcCardsGrid.Columns = cols;
        }
        if (TlKpiGrid != null && ActualWidth > 200)
        {
            int kCols = ActualWidth < 940.0 ? 2 : 3;
            if (TlKpiGrid.Columns != kCols) TlKpiGrid.Columns = kCols;
        }
        if (TLineLeftCol != null && ActualWidth > 200)
        {
            double leftW = Math.Clamp(ActualWidth * 0.34, 316.0, 392.0);
            TLineLeftCol.Width = new GridLength(leftW);
        }
    }

    private void SelectToolsTab(ToolsTab tab)
    {
        if (_tab == tab) return;
        _tab = tab;
        Refresh();
    }

    private void TabTLine_Click(object s, RoutedEventArgs e) => SelectToolsTab(ToolsTab.TLine);
    private void TabCalc_Click(object s, RoutedEventArgs e) => SelectToolsTab(ToolsTab.Calculators);
    private void TabMatch_Click(object s, RoutedEventArgs e) => SelectToolsTab(ToolsTab.Matching);

    internal void SyncFromActiveChain()
    {
        var eval = _app.GetCachedEval();
        var sum = eval.Summary;
        double fMhz = Math.Max(sum.Direction == RFPlanner.Core.Models.ChainDirection.Transmit ? sum.FinalFreqMhz : sum.EffectiveFreqMhz, 1.0);
        double fGhz = Math.Round(fMhz / 1000.0, 4);
        double z0 = _app.Project.Config.PlotImpedanceOhm();

        // 1. Transmission line & Matching frequency / Z0
        TlFreqBox.Text = fGhz.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        MatchUnit.SelectedIndex = fMhz >= 1000.0 ? 1 : 0;
        MatchFrequency.Text = (fMhz >= 1000.0 ? fGhz : Math.Round(fMhz, 3)).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        MatchZ0.Text = z0.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        // 2. Calculators: Pout, FSPL freq, Noise (BW, Temp, NF, SNR), Wavelength freq, Atten Z0
        CalcDbmBox.Text = sum.OutputPowerDbm.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        CalcFreqGhzBox.Text = fGhz.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        CalcWaveFreqBox.Text = fGhz.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        CalcBwBox.Text = sum.EffectiveBandwidthMhz.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        CalcTempKBox.Text = sum.EffectiveTempK.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        CalcNfBox.Text = sum.TotalNfDb.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        CalcSnrBox.Text = _app.Project.Config.RequiredSnrDb.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        CalcAttZ0Box.Text = z0.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        CalcImPoutBox.Text = sum.OutputPowerDbm.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        if (sum.TotalOip3Dbm.HasValue)
            CalcImOip3Box.Text = sum.TotalOip3Dbm.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        RecomputeTLine();
        RecomputeMatching();
        _app.StatusMessage = AppLanguage.Pick(
            $"已从当前链路同步：{RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMhz)} · Z₀ {z0:0.#} Ω · BW {sum.EffectiveBandwidthMhz:0.##} MHz · NF {sum.TotalNfDb:F2} dB",
            $"Synced from active chain: {RFPlanner.Core.Engines.CascadeEngine.FormatFreq(fMhz)} · Z₀ {z0:0.#} Ω · BW {sum.EffectiveBandwidthMhz:0.##} MHz · NF {sum.TotalNfDb:F2} dB");
        _app.NotifyShellMeta();
    }

    internal string BuildActiveToolSummaryText() => _tab switch
    {
        ToolsTab.TLine => $"Z0: {KpiZVal.Text} ({KpiZSub.Text}) | er_eff: {KpiErVal.Text} | lambda_g: {KpiWaveVal.Text} | ElecLen: {KpiElecVal.Text} | Loss: {KpiLossVal.Text} | Skin/Weff: {KpiSkinVal.Text}",
        ToolsTab.Matching => string.IsNullOrWhiteSpace(MatchReadout.Text) ? MatchStatus.Text : MatchReadout.Text,
        _ => string.Join(Environment.NewLine, new[]
        {
            $"Power: {CalcPowerResult.Text}",
            $"VSWR: {CalcVswrResult.Text}",
            $"FSPL: {CalcFsplResult.Text}",
            $"Noise/MDS: {CalcNoiseResult.Text}",
            $"Attenuator: {CalcAttResult.Text}",
            $"IMD3/SFDR: {CalcIm3Result.Text}",
            $"Friis: {CalcFriisResult.Text}",
            $"Wave/Skin: {CalcWaveSkinResult.Text}"
        }.Where(s => !string.IsNullOrWhiteSpace(s)))
    };

    private void SyncFromChain_Click(object s, RoutedEventArgs e) => SyncFromActiveChain();

    private void CopyToolsResult_Click(object s, RoutedEventArgs e)
    {
        string text = BuildActiveToolSummaryText();
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            _app.StatusMessage = AppLanguage.Pick("已复制射频工具计算结果到剪贴板", "Copied RF tool results to clipboard");
            _app.NotifyShellMeta();
        }
        catch { }
    }
}
