using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class SystemSettingsDialog
{
    private readonly List<BandSpecRule> _bandRulesDraft = new();

    private void InitV130SpecFields()
    {
        var cfg = _app.Project.Config;
        var inv = CultureInfo.InvariantCulture;
        TargetGainMaxBox.Text = cfg.TargetMaxGainDb?.ToString("0.####", inv) ?? "";
        TargetFlatnessBox.Text = cfg.TargetMaxGainFlatnessDb?.ToString("0.####", inv) ?? "";
        _bandRulesDraft.Clear();
        if (cfg.BandSpecRules != null)
            _bandRulesDraft.AddRange(cfg.BandSpecRules.Where(r => r != null).Select(r => r.Clone()));
        RebuildBandRulesUi();
    }

    private void ApplyV130SpecsToDraft(SystemConfig draftCfg)
    {
        draftCfg.TargetMaxGainDb = ParseOpt(TargetGainMaxBox);
        double? flat = ParseOpt(TargetFlatnessBox);
        draftCfg.TargetMaxGainFlatnessDb = flat is double f && f >= 0.0 ? f : null;

        var validRules = _bandRulesDraft
            .Where(r => double.IsFinite(r.FreqStartMhz) && double.IsFinite(r.FreqStopMhz) && r.FreqStartMhz > 0.0 && r.FreqStopMhz > 0.0)
            .Select(r =>
            {
                var c = r.Clone();
                if (c.FreqStartMhz > c.FreqStopMhz) (c.FreqStartMhz, c.FreqStopMhz) = (c.FreqStopMhz, c.FreqStartMhz);
                return c;
            })
            .ToList();
        draftCfg.BandSpecRules = validRules.Count > 0 ? validRules : null;
    }

    private void RebuildBandRulesUi()
    {
        BandRulesPanel.Children.Clear();
        if (_bandRulesDraft.Count == 0)
        {
            var hint = new TextBlock
            {
                Text = Pick("暂无分段规则（全部频点统一采用上方全局门限）", "No subband rules (all frequencies use global targets above)"),
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 4)
            };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            BandRulesPanel.Children.Add(hint);
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < _bandRulesDraft.Count; i++)
        {
            int idx = i;
            var rule = _bandRulesDraft[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBox MakeBox(string val, string tip, int col, Action<string> onChanged)
            {
                var tb = new TextBox
                {
                    Text = val,
                    Style = (Style)FindResource("CompactField"),
                    Margin = new Thickness(0, 0, 4, 0),
                    ToolTip = tip
                };
                tb.TextChanged += (_, _) => onChanged(tb.Text);
                Grid.SetColumn(tb, col);
                row.Children.Add(tb);
                return tb;
            }

            MakeBox(rule.Name, Pick("频段名称（如 低频段）", "Subband name"), 0, t => rule.Name = t.Trim());
            MakeBox(rule.FreqStartMhz > 0 ? rule.FreqStartMhz.ToString("0.###", inv) : "", Pick("起始频率 MHz", "Start Freq (MHz)"), 1,
                t => { if (double.TryParse(t, NumberStyles.Float, inv, out double v)) rule.FreqStartMhz = v; });
            MakeBox(rule.FreqStopMhz > 0 ? rule.FreqStopMhz.ToString("0.###", inv) : "", Pick("截止频率 MHz", "Stop Freq (MHz)"), 2,
                t => { if (double.TryParse(t, NumberStyles.Float, inv, out double v)) rule.FreqStopMhz = v; });
            MakeBox(rule.MinGainDb?.ToString("0.##", inv) ?? "", Pick("增益下限 dB", "Min Gain (dB)"), 3,
                t => rule.MinGainDb = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null);
            MakeBox(rule.MaxGainDb?.ToString("0.##", inv) ?? "", Pick("增益上限 dB", "Max Gain (dB)"), 4,
                t => rule.MaxGainDb = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null);
            MakeBox(rule.MaxNfDb?.ToString("0.##", inv) ?? "", Pick("NF 上限 dB", "Max NF (dB)"), 5,
                t => rule.MaxNfDb = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null);
            MakeBox(rule.MinIip3Dbm?.ToString("0.##", inv) ?? "", Pick("IIP3 下限 dBm", "Min IIP3 (dBm)"), 6,
                t => rule.MinIip3Dbm = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null);

            var delBtn = new Button
            {
                Content = "×",
                Style = (Style)FindResource("MiniPillButton"),
                Width = 24,
                Height = 24,
                Padding = new Thickness(0)
            };
            delBtn.Click += (_, _) => { _bandRulesDraft.RemoveAt(idx); RebuildBandRulesUi(); };
            Grid.SetColumn(delBtn, 7);
            row.Children.Add(delBtn);

            BandRulesPanel.Children.Add(row);
        }
    }

    private void AddBandRule_Click(object sender, RoutedEventArgs e)
    {
        var cfg = _app.Project.Config;
        double f1 = cfg.WorkFrequencyStartMhz ?? Math.Max(cfg.CenterFreqMhz * 0.8, 100.0);
        double f2 = cfg.WorkFrequencyStopMhz ?? (f1 * 1.5);
        _bandRulesDraft.Add(new BandSpecRule
        {
            Name = Pick($"频段 {_bandRulesDraft.Count + 1}", $"Band {_bandRulesDraft.Count + 1}"),
            FreqStartMhz = Math.Round(f1, 1),
            FreqStopMhz = Math.Round(f2, 1),
            MinGainDb = cfg.TargetMinGainDb,
            MaxNfDb = cfg.TargetMaxNfDb
        });
        RebuildBandRulesUi();
    }
}
