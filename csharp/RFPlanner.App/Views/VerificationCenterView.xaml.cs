using System.Windows;
using System.Windows.Controls;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class VerificationCenterView : UserControl
{
    private readonly AppController _app;
    private bool _syncing;
    private ComplianceMatrixResult? _lastCompliance;

    public VerificationCenterView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();
        InitLocalizedStaticText();
        if (initialRefresh) Refresh();
    }

    private void InitLocalizedStaticText()
    {
        CompFreqCountLbl.Text = Pick("频点数", "Freq Pts");
        CompAllStatesChk.Content = Pick("遍历所有工况", "All States");
        CompAutoSfbChk.Content = Pick("滤波组按频点自动选通", "Auto-Track SFB");
        CompRunBtn.Content = Pick("重新扫描", "Re-Scan");
        CompJumpWorstBtn.Content = Pick("定位最差角点", "Jump to Worst");
        CompRestorePointBtn.Content = Pick("恢复原工作点", "Restore Point");
        HeatmapTitleText.Text = Pick("指标裕量热力图（频点 × 温度 × 工况）", "Spec Margin Heatmap (Freq × Temp × State)");
        HeatmapLegendText.Text = Pick("绿 ≥ 1.5 dB · 黄 0~1.5 dB · 红 < 0 dB（点击格点跳转排查）", "Green ≥ 1.5 dB · Amber 0~1.5 dB · Red < 0 dB (Click cell to jump)");
        WorstTableTitleText.Text = Pick("各指标最差角点汇总", "Worst-Case Corner by Metric");
        FlatnessTitleText.Text = Pick("带内增益平坦度核验（峰峰值）", "In-Band Gain Flatness (Peak-to-Peak)");

        VarCloneBtn.Content = Pick("+ 复制当前为新方案", "+ Clone as New Variant");
        VarPinBaselineBtn.Content = Pick("钉选当前为设计基线", "Pin Current as Baseline");
        VarClearBaselineBtn.Content = Pick("清除基线", "Clear Baseline");
        TradeWeightLbl.Text = Pick("综合评分侧重", "Scoring Focus");
        TradeExportHtmlBtn.Content = Pick("导出比选表 (HTML)", "Export Table (HTML)");
        TradeTableTitle.Text = Pick("多套架构方案横向对比", "Multi-Architecture Variant Comparison");

        int prevW = TradeWeightCombo.SelectedIndex < 0 ? 0 : TradeWeightCombo.SelectedIndex;
        _syncing = true;
        TradeWeightCombo.Items.Clear();
        TradeWeightCombo.Items.Add(Pick("均衡（性能45/裕量35/SWaP20）", "Balanced (45/35/20)"));
        TradeWeightCombo.Items.Add(Pick("射频性能优先（70/20/10）", "RF Performance (70/20/10)"));
        TradeWeightCombo.Items.Add(Pick("规格裕量优先（25/60/15）", "Compliance Margin (25/60/15)"));
        TradeWeightCombo.Items.Add(Pick("低功耗低成本优先（25/25/50）", "Low SWaP-C (25/25/50)"));
        TradeWeightCombo.SelectedIndex = Math.Clamp(prevW, 0, 3);
        _syncing = false;

        InvStageLbl.Text = Pick("目标分析级", "Target Stage");
        InvEditStageBtn.Content = Pick("编辑该级…", "Edit Stage…");
        InvExportCsvBtn.Content = Pick("导出可行域 (CSV)", "Export CSV");
        InvChartTitle.Text = Pick("单级 2D 参数可行域（Stage Gain vs 最大允许 NF）", "2D Parameter Feasible Region (Stage Gain vs Max Allowed NF)");
        InvLimitsTitle.Text = Pick("单级可容忍边界反解结果", "Solved Single-Stage Parameter Limits");
        SegmentBudgetTitle.Text = Pick("链路分段指标预算分配与超支检查", "Segment Budget Allocation & Check");
    }

    public void Refresh()
    {
        InitLocalizedStaticText();
        var eval = _app.GetCachedEval();
        var sum = eval.Summary;
        MaturityHeaderText.Text = Pick(
            $"数据成熟度 {sum.MaturityPct:F0}%（实测/手册 {sum.MeasuredOrDatasheetCount} · 估算 {sum.EstimatedCount} · 占位 {sum.PlaceholderCount}）",
            $"Data Maturity {sum.MaturityPct:F0}% (Meas/DS {sum.MeasuredOrDatasheetCount} · Est {sum.EstimatedCount} · TBD {sum.PlaceholderCount})");

        SyncSubTabVisuals();
        switch (_app.VerifyCenterSubTab)
        {
            case 1:
                RefreshTradeStudy();
                break;
            case 2:
                RefreshInverseBudget();
                break;
            default:
                RefreshComplianceMatrix();
                break;
        }
    }

    private void SyncSubTabVisuals()
    {
        int t = Math.Clamp(_app.VerifyCenterSubTab, 0, 2);
        TabComplianceBtn.Style = (Style)FindResource(t == 0 ? "SegmentedBtnActive" : "SegmentedBtn");
        TabTradeBtn.Style = (Style)FindResource(t == 1 ? "SegmentedBtnActive" : "SegmentedBtn");
        TabInverseBtn.Style = (Style)FindResource(t == 2 ? "SegmentedBtnActive" : "SegmentedBtn");
        CompliancePanel.Visibility = t == 0 ? Visibility.Visible : Visibility.Collapsed;
        TradeStudyPanel.Visibility = t == 1 ? Visibility.Visible : Visibility.Collapsed;
        InverseBudgetPanel.Visibility = t == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TabCompliance_Click(object sender, RoutedEventArgs e)
    {
        _app.VerifyCenterSubTab = 0;
        Refresh();
    }

    private void TabTrade_Click(object sender, RoutedEventArgs e)
    {
        _app.VerifyCenterSubTab = 1;
        Refresh();
    }

    private void TabInverse_Click(object sender, RoutedEventArgs e)
    {
        _app.VerifyCenterSubTab = 2;
        Refresh();
    }
}
