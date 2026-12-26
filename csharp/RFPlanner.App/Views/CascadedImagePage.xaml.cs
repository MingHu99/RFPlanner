using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Slim split-pane drawer for Multi-Stage Cascaded Image &amp; Formula Breakdown (zero horizontal scroll).
/// </summary>
public partial class CascadedImagePage : UserControl
{
    public sealed class FormulaDetailRowVm
    {
        public string TypeName { get; init; } = "";
        public string Formula { get; init; } = "";
        public string NumericSub { get; init; } = "";
        public string InputFreq { get; init; } = "";
        public double SortInputFreqMhz { get; init; }
        public string Offset { get; init; } = "";
        public string Path { get; init; } = "";
        public string Status { get; init; } = "";
        public string Advice { get; init; } = "";
        public string RiskTip { get; init; } = "";
        public int Severity { get; init; }
    }

    private readonly ObservableCollection<FormulaDetailRowVm> _rows = new();
    private FreqPlanAnalysis? _lastAnalysis;
    private FreqDisplayUnit _lastUnit = FreqDisplayUnit.Mhz;
    private bool _showAllResponses = true;
    private bool _cascadedEnabled;
    private bool _isTransmit;
    private bool _syncingToggle;
    private bool _embeddedMode;

    public bool EmbeddedMode
    {
        get => _embeddedMode;
        set
        {
            if (_embeddedMode == value) return;
            _embeddedMode = value;
            ApplyEmbeddedChrome();
        }
    }

    public event Action? BackRequested;
    public event Action<bool>? CascadedToggleChanged;

    public CascadedImagePage()
    {
        InitializeComponent();
        FormulaDetailGrid.ItemsSource = _rows;
    }

    private void UpdateToolbarVisibility()
    {
        DrawerTopBar.Visibility = !_embeddedMode || _lastAnalysis?.ActiveMixers.Count >= 2
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyEmbeddedChrome()
    {
        UpdateToolbarVisibility();
        if (_embeddedMode)
        {
            DrawerTitleText.Visibility = Visibility.Collapsed;
            DrawerCloseBtn.Visibility = Visibility.Collapsed;
            DrawerTopBar.Height = 32;
            DrawerTopBar.Padding = new Thickness(8, 0, 8, 0);
            DrawerTopBar.Margin = new Thickness(0, 0, 0, 6);
            DrawerTopBar.CornerRadius = new CornerRadius(5);
            DrawerTopBar.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");

            VerdictBannerBorder.Padding = new Thickness(8, 5, 8, 5);
            VerdictBannerBorder.Margin = new Thickness(0, 0, 0, 6);
            VerdictBannerBorder.CornerRadius = new CornerRadius(5);
            VerdictBannerBorder.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");

            TableCardBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            TableCardBorder.CornerRadius = new CornerRadius(0);
            TableCardBorder.Background = System.Windows.Media.Brushes.Transparent;
        }
        else
        {
            DrawerTitleText.Visibility = Visibility.Visible;
            DrawerCloseBtn.Visibility = Visibility.Visible;
            DrawerTopBar.Height = 48;
            DrawerTopBar.Padding = new Thickness(12, 0, 12, 0);
            DrawerTopBar.Margin = new Thickness(0, 0, 0, 10);
            DrawerTopBar.ClearValue(Border.BackgroundProperty);
            DrawerTopBar.ClearValue(Border.CornerRadiusProperty);

            VerdictBannerBorder.Padding = new Thickness(12, 8, 12, 8);
            VerdictBannerBorder.Margin = new Thickness(0, 0, 0, 10);
            VerdictBannerBorder.ClearValue(Border.BackgroundProperty);
            VerdictBannerBorder.ClearValue(Border.CornerRadiusProperty);

            TableCardBorder.ClearValue(Border.BorderThicknessProperty);
            TableCardBorder.ClearValue(Border.CornerRadiusProperty);
            TableCardBorder.ClearValue(Border.BackgroundProperty);
        }
    }

    public void Bind(FreqPlanAnalysis analysis, FreqDisplayUnit unit, string stateName, string flowText, bool cascadedEnabled = true, bool isTransmit = false)
    {
        _ = stateName;
        _ = flowText;
        _lastAnalysis = analysis;
        _lastUnit = unit;
        _cascadedEnabled = cascadedEnabled;
        _isTransmit = isTransmit;
        if (!cascadedEnabled) _showAllResponses = true;
        Render();
    }

    private void Render()
    {
        if (_lastAnalysis == null) return;
        var a = _lastAnalysis;
        bool useGhz = _lastUnit == FreqDisplayUnit.Ghz;
        string Fmt(double mhz) => useGhz ? $"{mhz * 0.001:0.###} GHz" : $"{mhz:0.#} MHz";

        bool multiStage = a.ActiveMixers.Count >= 2;
        UpdateToolbarVisibility();
        if (!multiStage || !_cascadedEnabled) _showAllResponses = true;
        _syncingToggle = true;
        SubCascadedToggleCheck.Visibility = multiStage ? Visibility.Visible : Visibility.Collapsed;
        SubCascadedToggleCheck.IsChecked = _cascadedEnabled;
        _syncingToggle = false;

        bool showFilterPills = multiStage && _cascadedEnabled;
        FilterAllBtn.Visibility = showFilterPills ? Visibility.Visible : Visibility.Collapsed;
        FilterExtraBtn.Visibility = showFilterPills ? Visibility.Visible : Visibility.Collapsed;

        var act = (Style)FindResource("CompactActivePillButton");
        var norm = (Style)FindResource("CompactPillButton");
        FilterExtraBtn.Style = !_showAllResponses ? act : norm;
        FilterAllBtn.Style = _showAllResponses ? act : norm;

        var extraOnly = a.Responses
            .Where(r => r.Kind is CascadedResponseKind.CascadedPrimaryImage or CascadedResponseKind.CascadedDoubleImage)
            .ToList();
        int overlapCnt = a.Responses.Count(r => r.OverlapsSystemInputBand);
        int intermOverlapCnt = a.Responses.Count(r => !r.OverlapsSystemInputBand && r.OverlapsIntermediateBand);
        if (overlapCnt > 0)
        {
            KpiVerdictMain.Text = _isTransmit
                ? Pick($"⚠ {overlapCnt} 项落入发射 RF 通带", $"⚠ {overlapCnt} inside TX RF passband")
                : Pick($"⚠ {overlapCnt} 项落入输入通带", $"⚠ {overlapCnt} inside input passband");
            KpiVerdictMain.SetResourceReference(TextBlock.ForegroundProperty, "DangerTextBrush");
        }
        else if (intermOverlapCnt > 0)
        {
            KpiVerdictMain.Text = Pick($"⚠ {intermOverlapCnt} 项落入中频通带", $"⚠ {intermOverlapCnt} inside IF passband");
            KpiVerdictMain.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
        }
        else if (a.Responses.Count > 0)
        {
            KpiVerdictMain.Text = Pick("✓ 全部位于通带外", "✓ All out-of-band");
            KpiVerdictMain.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
        }
        else
        {
            KpiVerdictMain.Text = Pick("暂无混频镜像", "No mixer images");
            KpiVerdictMain.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }

        var displayItems = _showAllResponses ? a.Responses : extraOnly;
        _rows.Clear();
        foreach (var resp in displayItems)
        {
            string offStr = useGhz
                ? $"{resp.OffsetFromSystemInputMhz * 0.001:+0.###;-0.###;0} GHz"
                : $"{resp.OffsetFromSystemInputMhz:+0.#;-0.#;0} MHz";
            int sev = resp.OverlapsSystemInputBand ? 2 : (resp.OverlapsIntermediateBand || resp.NearSystemInputBand ? 1 : 0);
            string status = resp.OverlapsSystemInputBand ? (_isTransmit ? Pick("⚠ 发射通带", "⚠ In TX RF Band") : Pick("⚠ 输入通带", "⚠ In RF Band"))
                : resp.OverlapsIntermediateBand ? Pick("⚠ 中频通带", "⚠ In IF Band")
                : resp.NearSystemInputBand ? Pick("⚠ 邻近通带", "⚠ Near Band")
                : Pick("带外正常", "Out-of-Band");

            string advice = _isTransmit
                ? (resp.OverlapsSystemInputBand
                    ? Pick("后级射频滤波无法抑制；建议调整中频/本振或采用 I/Q 镜像抑制上变频", "Post-mixer RF filter cannot reject; adjust IF/LO or use an I/Q image-reject upconverter")
                    : resp.NearSystemInputBand
                        ? Pick("紧邻发射通带边缘；需提高后级 RF/SFB 滤波器阶数或级间 IF 滤波", "Close to TX RF passband; steepen post-mixer RF/SFB or inter-stage IF filter")
                        : resp.Kind is CascadedResponseKind.DirectIfFeedthrough or CascadedResponseKind.DirectFinalFeedthrough
                            ? Pick("依靠混频器 LO→RF 隔离度、级间中频滤波与后级射频滤波联合抑制", "Rejected by mixer LO→RF isolation, inter-stage IF BPF, and post-mixer RF filtering")
                            : Pick("依靠级间中频滤波 + 后级射频带通/开关滤波组联合抑制", "Rejected by inter-stage IF BPF and post-mixer RF BPF/SFB"))
                : (resp.OverlapsSystemInputBand
                    ? Pick("前置滤波无法抑制；建议调整中频或采用镜像抑制混频", "Preselector cannot reject; adjust IF or use an image-reject mixer")
                    : resp.OverlapsIntermediateBand
                        ? Pick("中频滤波难以充分抑制；建议展宽前级与后级频差", "Hard for IF filter to reject; widen frequency separation between stages")
                        : resp.NearSystemInputBand
                            ? Pick("紧邻通带边缘；需提高预选滤波器阶数", "Close to passband edge; increase preselector filter order")
                            : resp.Kind is CascadedResponseKind.DirectIfFeedthrough or CascadedResponseKind.DirectImageFeedthrough or CascadedResponseKind.DirectFinalFeedthrough
                                ? Pick("依靠前级 RF→IF 隔离度及射频预选联合抑制", "Rejected by RF-to-IF isolation combined with RF preselection")
                                : Pick("射频预选 + 中频滤波联合抑制即可", "Rejected by RF preselector and IF filtering"));

            string numSub = resp.FormatNumericSubstitution(useGhz);
            _rows.Add(new FormulaDetailRowVm
            {
                TypeName = resp.ShortTag,
                Formula = resp.SymbolicFormula,
                NumericSub = numSub,
                InputFreq = Fmt(resp.InputFreqMhz),
                SortInputFreqMhz = resp.InputFreqMhz,
                Offset = offStr,
                Path = resp.PathFormula,
                Status = status,
                Advice = advice,
                RiskTip = Pick(
                    $"{resp.ShortTag}：{resp.SymbolicFormula} = {numSub} = {Fmt(resp.InputFreqMhz)}\n路径：{resp.PathFormula}\n建议：{advice}",
                    $"{resp.ShortTag}: {resp.SymbolicFormula} = {numSub} = {Fmt(resp.InputFreqMhz)}\nPath: {resp.PathFormula}\nAdvice: {advice}"),
                Severity = sev
            });
        }

        TableCountText.Text = displayItems.Count == a.Responses.Count
            ? Pick($"共 {displayItems.Count} 项", $"{displayItems.Count} items")
            : Pick($"显示 {displayItems.Count}/{a.Responses.Count} 项", $"{displayItems.Count}/{a.Responses.Count} shown");
        EmptyHintText.Visibility = displayItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (displayItems.Count == 0)
        {
            EmptyHintText.Text = a.Responses.Count == 0
                ? Pick("当前链路无混频镜像或直通响应。", "No mixer image or feedthrough responses in current chain.")
                : (multiStage && _cascadedEnabled && !_showAllResponses)
                    ? Pick("当前多级链路无额外级联镜像。点击「全部」可查看本级镜像与直通响应。", "No extra cascaded images. Switch to All to inspect local images and feedthrough.")
                    : Loc.Get("ImgPage.EmptySingle");
        }
        if (_rows.Count > 0 && FormulaDetailGrid.SelectedItem == null)
            FormulaDetailGrid.SelectedIndex = 0;
        UpdateSelectedDetailFooter();
    }

    private void UpdateSelectedDetailFooter()
    {
        if (FormulaDetailGrid.SelectedItem is FormulaDetailRowVm row)
        {
            DetailFormulaText.Text = Pick($"{row.TypeName}：{row.Formula} = {row.NumericSub}", $"{row.TypeName}: {row.Formula} = {row.NumericSub}");
            DetailOffsetText.Text = Pick($"距主频 {row.Offset}", $"Offset {row.Offset}");
            DetailPathText.Text = Pick($"路径：{row.Path}", $"Path: {row.Path}");
            SelectedDetailFooter.Visibility = Visibility.Visible;
        }
        else
        {
            SelectedDetailFooter.Visibility = Visibility.Collapsed;
        }
    }

    private void FormulaDetailGrid_SelectionChanged(object s, SelectionChangedEventArgs e) => UpdateSelectedDetailFooter();

    private void SubCascadedToggle_Click(object s, RoutedEventArgs e)
    {
        if (_syncingToggle) return;
        CascadedToggleChanged?.Invoke(SubCascadedToggleCheck.IsChecked == true);
    }

    private void FilterExtra_Click(object s, RoutedEventArgs e)
    {
        if (!_showAllResponses) return;
        _showAllResponses = false;
        Render();
    }

    private void FilterAll_Click(object s, RoutedEventArgs e)
    {
        if (_showAllResponses) return;
        _showAllResponses = true;
        Render();
    }

    private void Back_Click(object s, RoutedEventArgs e) => BackRequested?.Invoke();

    private void SubPage_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            BackRequested?.Invoke();
            e.Handled = true;
        }
    }
}
