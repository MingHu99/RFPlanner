using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class TemplateGalleryDialog : Window
{
    public sealed class TemplateCardItem
    {
        public int PresetIndex { get; init; }
        public string Name { get; init; } = "";
        public string Category { get; init; } = "rx"; // rx | tx | starter
        public string DirectionTag { get; init; } = "RX";
        public string SummaryLine { get; init; } = "";
        public int StageCount { get; init; }
        public List<string> StageBadges { get; init; } = [];
    }

    private readonly List<TemplateCardItem> _items;
    private readonly Dictionary<int, Border> _cardBorders = new();
    private string _filter = "all";
    private int _selectedPresetIndex;

    public int? ChosenPresetIndex { get; private set; }

    public TemplateGalleryDialog(int? currentPresetIndex = null)
    {
        InitializeComponent();
        MicaBackdropHelper.ApplyModernDialogChrome(this);
        _items = BuildTemplateItems();
        _selectedPresetIndex = currentPresetIndex ?? 0;
        if (!_items.Any(x => x.PresetIndex == _selectedPresetIndex))
            _selectedPresetIndex = _items[0].PresetIndex;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { DialogResult = false; Close(); e.Handled = true; }
            else if (e.Key == Key.Enter) { ConfirmLoad(); e.Handled = true; }
        };

        RebuildCards();
    }

    private static List<TemplateCardItem> BuildTemplateItems()
    {
        TemplateCardItem Make(int idx, Func<ChainProject> factory, string category, string descZh, string descEn)
        {
            var proj = factory();
            var badges = proj.Stages.Take(8).Select(ShortStageBadge).ToList();
            if (proj.Stages.Count > 8) badges.Add($"+{proj.Stages.Count - 8}");
            return new TemplateCardItem
            {
                PresetIndex = idx,
                Name = proj.Config.Name,
                Category = category,
                DirectionTag = proj.Config.Direction == ChainDirection.Transmit ? "TX" : "RX",
                SummaryLine = Pick(descZh, descEn),
                StageCount = proj.Stages.Count,
                StageBadges = badges
            };
        }

        return
        [
            Make(0, Presets.DualConversion20StageRx, "rx",
                "限幅保护 → 预选滤波 → 低噪放 → 两次下变频 → 中频驱动",
                "Limiter → Preselector → LNA → Dual Down-Conversion → IF Driver"),
            Make(5, Presets.Broadband2To18GHzRx, "rx",
                "限幅 → 滤波组 → 宽带 LNA → 均衡/衰减 → 一次下变频",
                "Limiter → Filter Bank → LNA → Equalizer/DSA → Single Down-Conversion"),
            Make(2, Presets.LimiterLnaFrontEnd, "rx",
                "电缆 → 大功率限幅 → 预选带通 → 双级超低噪 LNA 前端",
                "Cable → High-Power Limiter → BPF → Dual-Stage Ultra-Low-NF LNA"),
            Make(6, Presets.RfFrontendMatrix, "rx",
                "输入开关 → 低噪放 → 均衡/衰减 → 1分4功分开关矩阵",
                "SPDT Switch → LNA → EQ/DSA → 4-Way Splitter Switch Matrix"),
            Make(1, Presets.DualConversionTx, "tx",
                "基带低通 → 二次上变频 → 滤波组 → GaN 功放 → 耦合输出",
                "Baseband LPF → Dual Up-Conversion → SFB → GaN PA → Coupler"),
            Make(7, Presets.Broadband2To18GHzTx, "tx",
                "中频激励 → 数控衰减 → 宽带上变频 → 驱动与功放 → 耦合检测",
                "IF Drive → DSA → Upconverter → Driver & PA → Output Coupler"),
            Make(3, () => Presets.BlankChain(includeAmplifier: true), "starter",
                "单级 18 dB 放大器起点，适合快速试算或自定义搭建",
                "Single 18 dB amplifier starter for rapid trade studies"),
            Make(AppController.RequirementsPreset, () => Presets.BlankChain(includeAmplifier: false), "starter",
                "0 级空白链路，从频率规划与系统指标定义开始",
                "Empty 0-stage chain starting from frequency planning & spec definition")
        ];
    }

    private static string ShortStageBadge(Stage s) => s.Kind switch
    {
        StageKind.Amplifier => "Amp",
        StageKind.Filter => s.EffectiveFilterType() switch
        {
            FilterType.LowPass => "LPF",
            FilterType.HighPass => "HPF",
            FilterType.BandStop => "BSF",
            _ => "BPF"
        },
        StageKind.SwitchFilterBank => "SFB",
        StageKind.Mixer => "Mix",
        StageKind.Attenuator => s.EffectiveAttenuatorType() switch
        {
            AttenuatorType.Dsa => "DSA",
            AttenuatorType.Vva => "VVA",
            _ => "Att"
        },
        StageKind.Equalizer => "EQ",
        StageKind.Switch => "SW",
        StageKind.Splitter => "Spl",
        StageKind.Coupler => "Cpl",
        StageKind.Limiter => "Lim",
        StageKind.Cable => "Cbl",
        _ => "RF"
    };

    private void SetFilter(string filter)
    {
        _filter = filter;
        FilterAllBtn.Style = (Style)FindResource(_filter == "all" ? "ActivePillButton" : "MiniPillButton");
        FilterRxBtn.Style = (Style)FindResource(_filter == "rx" ? "ActivePillButton" : "MiniPillButton");
        FilterTxBtn.Style = (Style)FindResource(_filter == "tx" ? "ActivePillButton" : "MiniPillButton");
        FilterStarterBtn.Style = (Style)FindResource(_filter == "starter" ? "ActivePillButton" : "MiniPillButton");
        RebuildCards();
    }

    private void FilterAll_Click(object s, RoutedEventArgs e) => SetFilter("all");
    private void FilterRx_Click(object s, RoutedEventArgs e) => SetFilter("rx");
    private void FilterTx_Click(object s, RoutedEventArgs e) => SetFilter("tx");
    private void FilterStarter_Click(object s, RoutedEventArgs e) => SetFilter("starter");

    private void RebuildCards()
    {
        CardsPanel.Children.Clear();
        _cardBorders.Clear();

        var visible = _filter == "all" ? _items : _items.Where(x => x.Category == _filter).ToList();
        if (visible.Count > 0 && !visible.Any(x => x.PresetIndex == _selectedPresetIndex))
            _selectedPresetIndex = visible[0].PresetIndex;

        foreach (var item in visible)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1.4),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 0, 0, 9),
                Cursor = Cursors.Hand
            };
            card.SetResourceReference(Border.BackgroundProperty, "GlassCardBrush");

            var sp = new StackPanel();
            var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var metaPill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            metaPill.SetResourceReference(Border.BackgroundProperty,
                item.Category == "tx" ? "WarningSoftBrush" : item.Category == "starter" ? "GlassSubtleBrush" : "AccentSoftBrush");
            var metaTb = new TextBlock
            {
                Text = item.StageCount > 0
                    ? Pick($"{item.DirectionTag} · {item.StageCount} 级", $"{item.DirectionTag} · {item.StageCount} stg")
                    : Pick("空链路", "Blank"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold
            };
            metaTb.SetResourceReference(TextBlock.ForegroundProperty,
                item.Category == "tx" ? "WarningTextBrush" : item.Category == "starter" ? "TextSecondaryBrush" : "AccentTextBrush");
            metaPill.Child = metaTb;
            DockPanel.SetDock(metaPill, Dock.Right);
            topRow.Children.Add(metaPill);

            var titleTb = new TextBlock
            {
                Text = item.Name,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titleTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            topRow.Children.Add(titleTb);
            sp.Children.Add(topRow);

            var descTb = new TextBlock
            {
                Text = item.SummaryLine,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, item.StageBadges.Count > 0 ? 7 : 0)
            };
            descTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            sp.Children.Add(descTb);

            if (item.StageBadges.Count > 0)
            {
                var badgesPanel = new WrapPanel();
                foreach (var badge in item.StageBadges)
                {
                    var b = new Border
                    {
                        CornerRadius = new CornerRadius(4),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(6, 1.5, 6, 1.5),
                        Margin = new Thickness(0, 0, 5, 2)
                    };
                    b.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                    b.SetResourceReference(Border.BorderBrushProperty, "AccentBorderBrush");
                    var bTb = new TextBlock { Text = badge, FontSize = 10.5, FontWeight = FontWeights.SemiBold };
                    bTb.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                    b.Child = bTb;
                    badgesPanel.Children.Add(b);
                }
                sp.Children.Add(badgesPanel);
            }

            card.Child = sp;
            int presetIdx = item.PresetIndex;
            card.MouseLeftButtonDown += (_, e) =>
            {
                _selectedPresetIndex = presetIdx;
                RefreshSelectionVisuals();
                if (e.ClickCount >= 2)
                    ConfirmLoad();
            };

            _cardBorders[presetIdx] = card;
            CardsPanel.Children.Add(card);
        }

        RefreshSelectionVisuals();
    }

    private void RefreshSelectionVisuals()
    {
        foreach (var (idx, border) in _cardBorders)
        {
            bool sel = idx == _selectedPresetIndex;
            border.SetResourceReference(Border.BorderBrushProperty, sel ? "AccentBrush" : "HairlineBrush");
            border.SetResourceReference(Border.BackgroundProperty, sel ? "AccentSoftBrush" : "GlassCardBrush");
        }
        var cur = _items.FirstOrDefault(x => x.PresetIndex == _selectedPresetIndex);
        SelectedSummaryText.Text = cur != null
            ? Pick($"已选：{cur.Name}（双击卡片或点击「载入模板」）", $"Selected: {cur.Name} (double-click or click Load)")
            : "";
    }

    internal void SelectAndConfirmForTest(int presetIdx)
    {
        _selectedPresetIndex = presetIdx;
        ChosenPresetIndex = presetIdx;
    }

    private void ConfirmLoad()
    {
        ChosenPresetIndex = _selectedPresetIndex;
        DialogResult = true;
        Close();
    }

    private void Load_Click(object s, RoutedEventArgs e) => ConfirmLoad();
    private void Cancel_Click(object s, RoutedEventArgs e) { DialogResult = false; Close(); }
}
