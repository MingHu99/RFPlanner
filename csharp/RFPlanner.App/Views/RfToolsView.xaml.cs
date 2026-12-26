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
/// </summary>
public partial class RfToolsView : UserControl
{
    private readonly AppController _app;
    private bool _ready;
    private bool _showCalculators;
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
        TabTLineBtn.Style = !_showCalculators ? segAct : segNorm;
        TabCalcBtn.Style = _showCalculators ? segAct : segNorm;
        TLinePanel.Visibility = !_showCalculators ? Visibility.Visible : Visibility.Collapsed;
        CalcPanel.Visibility = _showCalculators ? Visibility.Visible : Visibility.Collapsed;

        UpdateResponsiveToolsLayout();
        if (!_showCalculators)
            RecomputeTLine();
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

    private void TabTLine_Click(object s, RoutedEventArgs e)
    {
        if (_showCalculators) { _showCalculators = false; Refresh(); }
    }

    private void TabCalc_Click(object s, RoutedEventArgs e)
    {
        if (!_showCalculators) { _showCalculators = true; Refresh(); }
    }
}
