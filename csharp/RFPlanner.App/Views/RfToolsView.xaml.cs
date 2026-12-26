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
}
