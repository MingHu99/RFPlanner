using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RFPlanner.App.Controls;
using RFPlanner.Core.Engines;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class RfToolsView
{
    private bool _settingMatchPorts;
    private bool _showMatchResponse;

    private sealed record MatchCard(ImpedanceMatchSolution Solution, string Name, string Metrics, string Schematic);

    private void MatchPreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || MatchPreset.SelectedIndex <= 0) return;
        _settingMatchPorts = true;
        try
        {
            MatchRs.Text = "50";
            MatchXs.Text = "0";
            (MatchRl.Text, MatchXl.Text) = MatchPreset.SelectedIndex switch
            {
                1 => ("12", "-18"),
                2 => ("200", "0"),
                _ => ("15", "25")
            };
        }
        finally { _settingMatchPorts = false; }
        RecomputeMatching();
    }

    private void MatchPort_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _settingMatchPorts) return;
        MatchPreset.SelectedIndex = 0;
        RecomputeMatching();
    }

    private void MatchUnit_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || !TryParse(MatchFrequency, out double value)) return;
        double converted = MatchUnit.SelectedIndex == 1 ? value / 1000 : value * 1000;
        MatchFrequency.Text = converted.ToString("G15", CultureInfo.InvariantCulture);
    }

    private void MatchingInput_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) RecomputeMatching();
    }

    private static double ComponentQ(TextBox box)
    {
        if (box.Text.Trim() is "" or "∞") return double.PositiveInfinity;
        return TryParse(box, out double q) ? q : double.NaN;
    }

    private void RecomputeMatching()
    {
        if (_tab != ToolsTab.Matching) return;
        var topology = (MatchTopology)MatchTopologyBox.SelectedIndex;
        MatchQ.IsEnabled = topology != MatchTopology.L;
        MatchMinimum.Text = MatchStatus.Text = "";
        void Clear(string message)
        {
            MatchCandidates.ItemsSource = null;
            MatchReadout.Text = "";
            MatchExport.IsEnabled = false;
            MatchChart.SetEmptyState(message, "");
        }

        if (!TryParse(MatchRs, out double rs) || !TryParse(MatchRl, out double rl) || rs <= 0 || rl <= 0 ||
            !TryParse(MatchXs, out double xs) || !TryParse(MatchXl, out double xl))
        {
            Clear(Pick("请输入有效阻抗，电阻须大于零", "Enter valid impedances with positive resistance"));
            return;
        }
        var zSource = new System.Numerics.Complex(rs, xs);
        var zLoad = new System.Numerics.Complex(rl, xl);
        double minQ = ImpedanceMatchEngine.MinimumQ(zSource, zLoad, topology);
        MatchMinimum.Text = $"Qmin = {minQ:G5}";
        double q = TryParse(MatchQ, out double loaded) ? loaded : double.NaN;
        if (MatchQ.IsEnabled && !(q > minQ))
        {
            MatchStatus.Text = $"Π / T    Q > {minQ:G8}";
            if (topology != MatchTopology.Auto)
            {
                Clear(Pick("请增大负载 Q", "Increase loaded Q"));
                return;
            }
        }
        if (!TryParse(MatchFrequency, out double f) || f <= 0 || !TryParse(MatchZ0, out double z0) || z0 <= 0)
        {
            Clear(Pick("频率和 Z₀ 须大于零", "Frequency and Z₀ must be positive"));
            return;
        }
        double ql = ComponentQ(MatchQl), qc = ComponentQ(MatchQc);
        if (!(ql > 0 && qc > 0))
        {
            Clear(Pick("元件 Q 须大于零", "Component Q must be positive"));
            return;
        }
        double mhz = MatchUnit.SelectedIndex == 1 ? f * 1000 : f;
        if (!double.IsFinite(mhz))
        {
            Clear(Pick("频率超出范围", "Frequency out of range"));
            return;
        }
        var input = new ImpedanceMatchInput(mhz, new(rs, xs), new(rl, xl), topology, q, ql, qc, z0);
        var cards = ImpedanceMatchEngine.Synthesize(input).Select(MakeMatchCard).ToList();
        if (cards.Count == 0)
        {
            Clear(Pick("无可实现的匹配方案", "No realizable match"));
            return;
        }

        var previous = (MatchCandidates.SelectedItem as MatchCard)?.Solution;
        var selected = cards.FirstOrDefault(c => c.Solution.Topology == previous?.Topology &&
            c.Solution.Steps.Select(s => s.Element.Kind).SequenceEqual(previous.Steps.Select(s => s.Element.Kind)));
        MatchCandidates.ItemsSource = cards;
        MatchCandidates.SelectedItem = selected ?? cards[0];
        MatchCandidates.ScrollIntoView(MatchCandidates.SelectedItem);
        MatchExport.IsEnabled = true;
    }

    private static MatchCard MakeMatchCard(ImpedanceMatchSolution solution)
    {
        string topology = solution.Topology == MatchTopology.Pi ? "Π" : solution.Topology.ToString();
        string name = solution.Response switch
        {
            MatchResponse.LowPass => Pick("低通", "Low-pass"),
            MatchResponse.HighPass => Pick("高通", "High-pass"),
            MatchResponse.Mixed => Pick("混合", "Mixed"),
            _ => Pick("已匹配", "Matched")
        };
        string schematic = solution.Steps.Count == 0 ? Pick("直连", "Direct connection") :
            string.Join("  →  ", solution.Steps.Select(s => $"{RfChartCanvas.StepLabel(s.Element)} {s.Element.EngineeringValue}"));
        string limit = solution.BandwidthLimited ? "≥" : "";
        string metrics = $"Q {solution.LoadedQ:G4}     BW {limit}{solution.FractionalBandwidth * 100:F2}%     IL {Math.Abs(solution.InsertionLossDb):F3} dB";
        return new(solution, $"{topology}  ·  {name}", metrics, schematic);
    }

    private void MatchCandidate_Changed(object sender, SelectionChangedEventArgs e) => DrawMatch();

    private void MatchPlot_Click(object sender, RoutedEventArgs e)
    {
        _showMatchResponse = sender == MatchResponseBtn;
        MatchSmithBtn.Style = (Style)FindResource(_showMatchResponse ? "SegmentedBtn" : "SegmentedBtnActive");
        MatchResponseBtn.Style = (Style)FindResource(_showMatchResponse ? "SegmentedBtnActive" : "SegmentedBtn");
        MatchGrid.Visibility = _showMatchResponse ? Visibility.Collapsed : Visibility.Visible;
        DrawMatch();
    }

    private void MatchGrid_Click(object sender, RoutedEventArgs e) => DrawMatch();

    private void MatchExport_Click(object sender, RoutedEventArgs e) => MatchChart.OpenExportMenu(MatchExport);

    private void DrawMatch()
    {
        if (MatchCandidates.SelectedItem is not MatchCard card) return;
        var solution = card.Solution;
        var point = solution.DesignPoint;
        var z = point.ZinOhm;
        string s11 = point.S11Db < -150 ? "< −150" : point.S11Db.ToString("F2", CultureInfo.InvariantCulture);
        double x = Math.Abs(z.Imaginary) < 1e-10 ? 0 : z.Imaginary;
        MatchReadout.Text = $"Zin {z.Real:G6} {(x < 0 ? "−" : "+")} j{Math.Abs(x):G6} Ω     S11 {s11} dB     VSWR {point.Vswr:F3}";
        if (!_showMatchResponse)
        {
            MatchChart.SetSmithMatchingChart($"{point.FrequencyMhz:G6} MHz", solution, solution.Input.Z0Ohm,
                MatchGrid.IsChecked == true);
            return;
        }

        bool ghz = MatchUnit.SelectedIndex == 1;
        var labels = solution.Sweep.Select(p =>
            (p.FrequencyMhz / (ghz ? 1000 : 1)).ToString("G7", CultureInfo.InvariantCulture)).ToList();
        MatchChart.SetLineChart(card.Name, "dB", labels,
        [
            new ChartSeries
            {
                Name = "S11", Color = Color.FromRgb(0x03, 0x69, 0xA1), Marker = ChartMarkerShape.None,
                Values = solution.Sweep.Select(p => (double?)Math.Max(-320, p.S11Db)).ToList()
            },
            new ChartSeries
            {
                Name = "S21", Color = Color.FromRgb(0x04, 0x78, 0x57), Marker = ChartMarkerShape.None,
                Values = solution.Sweep.Select(p => (double?)p.S21Db).ToList()
            }
        ], [new ChartReferenceLine { Label = "−10 dB", Value = -10 }],
            xAxisTitle: ghz ? "GHz" : "MHz", yMinOverride: -60, yMaxOverride: 2, yStepOverride: 10);
    }
}
