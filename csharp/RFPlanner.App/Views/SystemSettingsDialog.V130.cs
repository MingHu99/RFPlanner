using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class SystemSettingsDialog
{
    private readonly List<BandSpecRule> _bandRulesDraft = new();
    private readonly List<(TextBox Start, TextBox Stop, TextBox GMin, TextBox GMax, TextBox NfMax, TextBox Ip3Min)> _bandRuleBoxes = new();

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
            .Where(r => double.IsFinite(r.FreqStartMhz) && double.IsFinite(r.FreqStopMhz)
                && r.FreqStartMhz > 0.0 && r.FreqStopMhz > 0.0
                && Math.Abs(r.FreqStopMhz - r.FreqStartMhz) > 1e-9)
            .Select(r =>
            {
                var c = r.Clone();
                if (c.FreqStartMhz > c.FreqStopMhz) (c.FreqStartMhz, c.FreqStopMhz) = (c.FreqStopMhz, c.FreqStartMhz);
                if (c.MinGainDb.HasValue && c.MaxGainDb.HasValue && c.MinGainDb.Value > c.MaxGainDb.Value)
                    (c.MinGainDb, c.MaxGainDb) = (c.MaxGainDb, c.MinGainDb);
                return c;
            })
            .ToList();
        draftCfg.BandSpecRules = validRules.Count > 0 ? validRules : null;
    }

    private void ValidateBandRules(List<string> errors)
    {
        var inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < _bandRuleBoxes.Count; i++)
        {
            var b = _bandRuleBoxes[i];
            b.Start.Tag = null;
            b.Stop.Tag = null;
            b.GMin.Tag = null;
            b.GMax.Tag = null;
            b.NfMax.Tag = null;
            b.Ip3Min.Tag = null;

            bool okF1 = double.TryParse((b.Start.Text ?? "").Trim(), NumberStyles.Float, inv, out double f1) && double.IsFinite(f1) && f1 > 0.0;
            bool okF2 = double.TryParse((b.Stop.Text ?? "").Trim(), NumberStyles.Float, inv, out double f2) && double.IsFinite(f2) && f2 > 0.0;
            if (!okF1) b.Start.Tag = "Invalid";
            if (!okF2) b.Stop.Tag = "Invalid";
            if (!okF1 || !okF2 || Math.Abs(f2 - f1) <= 1e-9)
            {
                if (okF1 && okF2) { b.Start.Tag = "Invalid"; b.Stop.Tag = "Invalid"; }
                errors.Add(Pick($"分段规则 #{i + 1} 起止频率无效（需为正数且起止不等）", $"Subband rule #{i + 1}: Start/Stop frequencies must be positive and distinct"));
            }

            double? gMin = ParseOptStrict(b.GMin, out bool badGMin);
            double? gMax = ParseOptStrict(b.GMax, out bool badGMax);
            double? nfMax = ParseOptStrict(b.NfMax, out bool badNf);
            double? ip3 = ParseOptStrict(b.Ip3Min, out bool badIp3);
            if (badGMin) { b.GMin.Tag = "Invalid"; errors.Add(Pick($"分段规则 #{i + 1} 增益下限须为数字", $"Subband #{i + 1} Min Gain must be numeric")); }
            if (badGMax) { b.GMax.Tag = "Invalid"; errors.Add(Pick($"分段规则 #{i + 1} 增益上限须为数字", $"Subband #{i + 1} Max Gain must be numeric")); }
            if (gMin.HasValue && gMax.HasValue && gMax.Value < gMin.Value)
            {
                b.GMin.Tag = "Invalid"; b.GMax.Tag = "Invalid";
                errors.Add(Pick($"分段规则 #{i + 1} 增益上限不能小于下限", $"Subband #{i + 1} Max Gain < Min Gain"));
            }
            if (badNf || (nfMax.HasValue && nfMax.Value < 0.0))
            {
                b.NfMax.Tag = "Invalid";
                errors.Add(Pick($"分段规则 #{i + 1} NF 上限须为非负数", $"Subband #{i + 1} Max NF must be ≥ 0"));
            }
            if (badIp3)
            {
                b.Ip3Min.Tag = "Invalid";
                errors.Add(Pick($"分段规则 #{i + 1} IP3 下限须为数字", $"Subband #{i + 1} Min IP3 must be numeric"));
            }
        }
    }

    private static double? ParseOptStrict(TextBox tb, out bool invalid)
    {
        invalid = false;
        string raw = (tb.Text ?? "").Trim();
        if (string.IsNullOrEmpty(raw)) return null;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
            return v;
        invalid = true;
        return null;
    }

    private void RebuildBandRulesUi()
    {
        BandRulesPanel.Children.Clear();
        _bandRuleBoxes.Clear();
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

        bool isTx = _app.Project.Config.Direction == ChainDirection.Transmit;
        double[] colWidths = [86, 66, 66, 60, 60, 60, 66];
        string[] colHeaders =
        [
            Pick("频段名", "Band"),
            Pick("起始MHz", "F1 MHz"),
            Pick("截止MHz", "F2 MHz"),
            "Gmin",
            "Gmax",
            "NFmax",
            isTx ? "OIP3min" : "IIP3min"
        ];
        var hdrGrid = new Grid { Margin = new Thickness(0, 0, 0, 3) };
        for (int c = 0; c < colWidths.Length; c++)
        {
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colWidths[c]) });
            var htb = new TextBlock { Text = colHeaders[c], FontSize = 10.5, Margin = new Thickness(2, 0, 4, 0) };
            htb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(htb, c);
            hdrGrid.Children.Add(htb);
        }
        hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        BandRulesPanel.Children.Add(hdrGrid);

        var inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < _bandRulesDraft.Count; i++)
        {
            int idx = i;
            var rule = _bandRulesDraft[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            for (int c = 0; c < colWidths.Length; c++)
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colWidths[c]) });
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
                tb.TextChanged += (_, _) => { onChanged(tb.Text); if (_ready) ValidateAllInputs(); };
                Grid.SetColumn(tb, col);
                row.Children.Add(tb);
                return tb;
            }

            MakeBox(rule.Name, Pick("频段名称（如 低频段）", "Subband name"), 0, t => rule.Name = t.Trim());
            var bStart = MakeBox(rule.FreqStartMhz > 0 ? rule.FreqStartMhz.ToString("0.###", inv) : "", Pick("起始频率 MHz", "Start Freq (MHz)"), 1,
                t => { if (double.TryParse(t, NumberStyles.Float, inv, out double v)) rule.FreqStartMhz = v; });
            var bStop = MakeBox(rule.FreqStopMhz > 0 ? rule.FreqStopMhz.ToString("0.###", inv) : "", Pick("截止频率 MHz", "Stop Freq (MHz)"), 2,
                t => { if (double.TryParse(t, NumberStyles.Float, inv, out double v)) rule.FreqStopMhz = v; });
            var bGMin = MakeBox(rule.MinGainDb?.ToString("0.##", inv) ?? "", Pick("增益下限 dB", "Min Gain (dB)"), 3,
                t => rule.MinGainDb = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null);
            var bGMax = MakeBox(rule.MaxGainDb?.ToString("0.##", inv) ?? "", Pick("增益上限 dB", "Max Gain (dB)"), 4,
                t => rule.MaxGainDb = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null);
            var bNf = MakeBox(rule.MaxNfDb?.ToString("0.##", inv) ?? "", Pick("NF 上限 dB", "Max NF (dB)"), 5,
                t => rule.MaxNfDb = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null);
            var bIp3 = isTx
                ? MakeBox(rule.MinOip3Dbm?.ToString("0.##", inv) ?? "", Pick("OIP3 下限 dBm", "Min OIP3 (dBm)"), 6,
                    t => rule.MinOip3Dbm = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null)
                : MakeBox(rule.MinIip3Dbm?.ToString("0.##", inv) ?? "", Pick("IIP3 下限 dBm", "Min IIP3 (dBm)"), 6,
                    t => rule.MinIip3Dbm = double.TryParse(t, NumberStyles.Float, inv, out double v) ? v : null);

            _bandRuleBoxes.Add((bStart, bStop, bGMin, bGMax, bNf, bIp3));

            var delBtn = new Button
            {
                Content = "×",
                Style = (Style)FindResource("MiniPillButton"),
                Width = 24,
                Height = 24,
                Padding = new Thickness(0)
            };
            delBtn.Click += (_, _) => { _bandRulesDraft.RemoveAt(idx); RebuildBandRulesUi(); if (_ready) ValidateAllInputs(); };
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
        if (_ready) ValidateAllInputs();
    }
}
