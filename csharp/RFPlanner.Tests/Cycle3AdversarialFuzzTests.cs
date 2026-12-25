using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Tests;

/// <summary>
/// Cycle 3 adversarial RF physics, storage &amp; export fuzz suite.
/// Tests 200+ randomized extreme chains, special XML/CSV character injection,
/// and strict OOXML/SVG/draw.io schema validity. Zero files written to C: drive.
/// </summary>
internal static class Cycle3AdversarialFuzzTests
{
    public static void RunAll()
    {
        TestHarness.RunTest("c3_fuzz_200_random_rf_chains_physics_and_sweep_invariants", TestFuzz200RandomChains);
        TestHarness.RunTest("c3_fuzz_xml_special_chars_ooxml_svg_drawio_html_exports", TestExportsWithSpecialCharsAndExtremeChains);
        TestHarness.RunTest("c3_fuzz_touchstone_malformed_and_edge_variants", TestTouchstoneAdversarialInputs);
    }

    private static string CreateWorkTempDir(string tag)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, $"_tmp_c3_{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryCleanupDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }

    private static ChainProject GenerateRandomChain(Random rng, int seedIdx, out Dictionary<string, Touchstone2Port> s2pMap)
    {
        s2pMap = new Dictionary<string, Touchstone2Port>();
        bool isTx = rng.Next(3) == 0;
        double[] freqPool = [0.05, 0.455, 10.7, 70.0, 433.0, 1575.42, 2450.0, 10000.0, 28000.0, 77000.0];
        double f0 = freqPool[rng.Next(freqPool.Length)];
        double bw = Math.Max(f0 * (0.005 + rng.NextDouble() * 0.15), 0.002);
        double pin = -130.0 + rng.NextDouble() * 155.0; // -130 .. +25 dBm
        double tempK = rng.Next(4) == 0 ? (15.0 + rng.NextDouble() * 485.0) : CascadeEngine.T0Kelvin;
        var method = rng.Next(2) == 0 ? Iip3Method.CoherentVoltage : Iip3Method.NonCoherentPower;

        var proj = new ChainProject
        {
            Config = new SystemConfig
            {
                Name = $"Fuzz_{seedIdx}",
                Direction = isTx ? ChainDirection.Transmit : ChainDirection.Receive,
                CenterFreqMhz = f0,
                BandwidthMhz = bw,
                InputPowerDbm = pin,
                TemperatureK = tempK,
                RequiredSnrDb = -5.0 + rng.NextDouble() * 25.0,
                Iip3Method = method,
                EnableLimiterClamping = rng.Next(2) == 0,
                EnableCompressionPropagation = rng.Next(2) == 0,
                FollowS2pInCascade = rng.Next(2) == 0,
                TargetMinGainDb = rng.Next(2) == 0 ? -10.0 + rng.NextDouble() * 40.0 : null,
                TargetMaxNfDb = rng.Next(2) == 0 ? 1.0 + rng.NextDouble() * 15.0 : null,
                TargetMinOp1dbDbm = rng.Next(2) == 0 ? -10.0 + rng.NextDouble() * 35.0 : null,
                TargetMinIip3Dbm = rng.Next(2) == 0 ? -30.0 + rng.NextDouble() * 40.0 : null,
                TargetMinSfdrDb = rng.Next(2) == 0 ? 30.0 + rng.NextDouble() * 50.0 : null,
                TargetMaxVswr = rng.Next(2) == 0 ? 1.5 + rng.NextDouble() * 1.5 : null,
                TargetMaxDcPowerW = rng.Next(2) == 0 ? 0.5 + rng.NextDouble() * 20.0 : null,
                TargetMinPoutDbm = rng.Next(2) == 0 ? -60.0 + rng.NextDouble() * 70.0 : null,
                TargetMaxSpurDbc = rng.Next(2) == 0 ? -80.0 + rng.NextDouble() * 30.0 : null
            },
            Stages = new List<Stage>(),
            States = new List<OperatingState>
            {
                new() { Id = "st-0", Name = "标称态" },
                new() { Id = "st-1", Name = "大信号态", InputPowerDbm = Math.Min(pin + 20.0, 30.0) }
            },
            ActiveState = rng.Next(2)
        };

        int stageCount = seedIdx % 25 == 0 ? 0 : rng.Next(1, 18);
        StageKind[] allKinds = Enum.GetValues<StageKind>();
        double curF = f0;
        int mixersAdded = 0;

        for (int i = 0; i < stageCount; i++)
        {
            StageKind kind = allKinds[rng.Next(allKinds.Length)];
            if (kind == StageKind.Mixer && mixersAdded >= 2)
                kind = StageKind.Amplifier;

            bool passive = kind.IsPassive();
            double gain = passive
                ? -(0.1 + rng.NextDouble() * 20.0)
                : (kind == StageKind.Mixer ? -(5.0 + rng.NextDouble() * 8.0) : (-5.0 + rng.NextDouble() * 30.0));
            double nf = passive ? Math.Abs(gain) : (0.5 + rng.NextDouble() * 12.0);
            double? oip3 = passive
                ? (rng.Next(4) == 0 ? 40.0 + rng.NextDouble() * 20.0 : null)
                : (rng.Next(6) == 0 ? null : 10.0 + rng.NextDouble() * 35.0);
            double? oip2 = rng.Next(2) == 0 ? (oip3.HasValue ? oip3.Value + 20.0 : 50.0) : null;
            double? op1 = passive && kind != StageKind.Limiter
                ? null
                : (rng.Next(6) == 0 ? null : (kind == StageKind.Limiter ? 5.0 + rng.NextDouble() * 15.0 : 0.0 + rng.NextDouble() * 30.0));

            var st = new Stage
            {
                Id = $"st-{seedIdx}-{i}",
                Group = i < stageCount / 2 ? "RF前端" : "中频后端",
                Name = $"{kind}_{i + 1}",
                PartNumber = $"PN-{i + 1}",
                Vendor = "FuzzCorp",
                Kind = kind,
                GainDb = Math.Round(gain, 2),
                NfDb = Math.Round(nf, 2),
                Oip3Dbm = oip3.HasValue ? Math.Round(oip3.Value, 1) : null,
                Oip2Dbm = oip2.HasValue ? Math.Round(oip2.Value, 1) : null,
                Op1dbDbm = op1.HasValue ? Math.Round(op1.Value, 1) : null,
                VswrIn = Math.Round(1.0 + rng.NextDouble() * 2.0, 2),
                VswrOut = Math.Round(1.0 + rng.NextDouble() * 2.0, 2),
                GainTolDb = rng.NextDouble() * 1.2,
                NfTolDb = rng.NextDouble() * 0.6,
                Oip3TolDb = rng.NextDouble() * 2.0,
                DcVoltageV = passive ? 0.0 : 5.0,
                DcCurrentMa = passive ? 0.0 : Math.Round(20.0 + rng.NextDouble() * 250.0, 1),
                UnitCost = Math.Round(rng.NextDouble() * 150.0, 1),
                Bypassed = rng.Next(9) == 0
            };

            if (kind == StageKind.Filter)
            {
                FilterType[] fts = [FilterType.LowPass, FilterType.HighPass, FilterType.BandPass, FilterType.BandStop];
                st.FilterType = fts[rng.Next(fts.Length)];
                st.FilterPassbandStartMhz = Math.Max(curF * 0.8, 0.002);
                st.FilterPassbandStopMhz = Math.Max(curF * 1.2, st.FilterPassbandStartMhz.Value + 0.01);
                st.FilterRejectionDb = 30.0 + rng.NextDouble() * 60.0;
                st.FilterOrder = rng.Next(2, 16);
                st.FilterApplyOutOfBandRejection = rng.Next(2) == 0;
                if (st.FilterType == FilterType.BandStop)
                {
                    st.FilterBsfPassLowMhz = st.FilterPassbandStartMhz * 0.7;
                    st.FilterBsfPassHighMhz = st.FilterPassbandStopMhz * 1.4;
                }
                if (rng.Next(2) == 0)
                {
                    st.FilterStopbandBands = new List<FilterStopbandSpec>
                    {
                        new() { FreqStartMhz = st.FilterPassbandStopMhz.Value * 1.3, FreqStopMhz = st.FilterPassbandStopMhz.Value * 1.6, RejectionDb = 65.0 }
                    };
                }
            }
            else if (kind == StageKind.SwitchFilterBank)
            {
                bool allOff = rng.Next(5) == 0;
                st.FilterBank = new FilterBankSpec
                {
                    AutoSelectByFreq = rng.Next(2) == 0,
                    ApplyOutOfBandRejection = rng.Next(2) == 0,
                    IsolationDb = 55.0,
                    Channels = new List<FilterBankChannel>
                    {
                        new() { Name = "CH1", FreqStartMhz = Math.Max(curF * 0.5, 0.002), FreqStopMhz = Math.Max(curF * 0.9, 0.005), InsertionLossDb = 1.8, RejectionDb = 45.0, FilterOrder = 5, Enabled = !allOff },
                        new() { Name = "CH2", FreqStartMhz = Math.Max(curF * 0.95, 0.006), FreqStopMhz = Math.Max(curF * 1.5, 0.02), InsertionLossDb = 2.1, RejectionDb = 55.0, FilterOrder = 7, Enabled = !allOff },
                        new() { Name = "THRU", IsThru = true, InsertionLossDb = 0.8, Enabled = !allOff && rng.Next(2) == 0 }
                    }
                };
            }
            else if (kind == StageKind.Coupler)
            {
                st.CouplerCouplingDb = rng.Next(2) == 0 ? 10.0 : 20.0;
                st.CouplerIsCoupledPort = rng.Next(2) == 0;
                st.GainDb = st.EffectiveCouplerBaseGainDb();
                st.NfDb = Math.Abs(st.GainDb);
            }
            else if (kind == StageKind.Equalizer)
            {
                st.EqualizerSlopeDb = 1.0 + rng.NextDouble() * 5.0;
            }
            else if (kind == StageKind.Mixer)
            {
                mixersAdded++;
                MixerMode mode = isTx
                    ? MixerMode.UpConvert
                    : (rng.Next(2) == 0 ? MixerMode.HighSideDown : MixerMode.LowSideDown);
                double targetIf = mode == MixerMode.UpConvert
                    ? curF + Math.Max(curF * 0.8, 10.0)
                    : Math.Max(curF * 0.25, 0.455);
                double lo = mode switch
                {
                    MixerMode.HighSideDown => curF + targetIf,
                    MixerMode.LowSideDown => Math.Max(curF - targetIf, Math.Max(curF * 0.1, 0.1)),
                    _ => Math.Max(targetIf - curF, Math.Max(curF * 0.2, 0.2))
                };
                st.Mixer = new MixerSpec
                {
                    Mode = mode,
                    LoFreqMhz = lo,
                    TargetIfMhz = targetIf,
                    AutoTrackLo = rng.Next(2) == 0,
                    LoDriveDbm = 13.0,
                    SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced)
                };
                if (!st.Bypassed) curF = targetIf;
            }

            if (rng.Next(10) == 0 && kind != StageKind.Mixer && kind != StageKind.SwitchFilterBank)
            {
                double s21Db = passive ? -Math.Max(Math.Abs(gain), 0.5) : Math.Clamp(gain, -10.0, 25.0);
                double fLo = Math.Max(curF * 0.5, 0.001);
                double fHi = Math.Max(curF * 1.5, fLo + 0.01);
                string s2pTxt = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "# MHz S DB R 50\n{0:G} -15 0 {1:F2} 0 -30 0 -15 0\n{2:G} -14 0 {1:F2} 0 -30 0 -14 0\n",
                    fLo, s21Db, fHi);
                s2pMap[st.Id] = Touchstone2Port.Parse($"{st.Id}.s2p", s2pTxt);
            }

            if (rng.Next(4) == 0 && proj.States.Count > 1)
                proj.States[1].StageGainDeltas[st.Id] = Math.Round(-6.0 + rng.NextDouble() * 8.0, 1);

            proj.Stages.Add(st);
        }

        return proj;
    }

    private static void AssertFinite(double v, string label)
    {
        TestHarness.Assert(double.IsFinite(v), $"Non-finite {label} = {v}");
    }

    private static void TestFuzz200RandomChains()
    {
        var rng = new Random(20261217);
        for (int idx = 0; idx < 200; idx++)
        {
            var proj = GenerateRandomChain(rng, idx, out var s2pMap);
            var eval = CascadeEngine.EvaluateChain(proj, s2pMap);
            var sum = eval.Summary;

            AssertFinite(sum.TotalGainDb, $"chain[{idx}].TotalGainDb");
            AssertFinite(sum.TotalNfDb, $"chain[{idx}].TotalNfDb");
            AssertFinite(sum.OutputPowerDbm, $"chain[{idx}].OutputPowerDbm");
            AssertFinite(sum.MdsDbm, $"chain[{idx}].MdsDbm");
            AssertFinite(sum.SensitivityDbm, $"chain[{idx}].SensitivityDbm");
            AssertFinite(sum.OutputNoiseFloorDbm, $"chain[{idx}].OutputNoiseFloorDbm");
            AssertFinite(sum.SnrOutDb, $"chain[{idx}].SnrOutDb");
            AssertFinite(sum.TotalDcPowerW, $"chain[{idx}].TotalDcPowerW");
            if (sum.TotalIip3Dbm.HasValue) AssertFinite(sum.TotalIip3Dbm.Value, $"chain[{idx}].TotalIip3Dbm");
            if (sum.TotalOp1dbDbm.HasValue) AssertFinite(sum.TotalOp1dbDbm.Value, $"chain[{idx}].TotalOp1dbDbm");
            if (sum.SfdrDb.HasValue) AssertFinite(sum.SfdrDb.Value, $"chain[{idx}].SfdrDb");

            TestHarness.Assert(sum.TotalNfDb >= -1e-9, $"chain[{idx}] negative TotalNfDb={sum.TotalNfDb}");
            TestHarness.AssertNear(sum.SensitivityDbm, sum.MdsDbm + proj.Config.RequiredSnrDb, 1e-6, $"chain[{idx}] Sensitivity=MDS+SNR");

            double nfPctSum = eval.Stages.Sum(s => s.NfContributionPct);
            if (sum.TotalNfDb > 1e-4)
                TestHarness.Assert(Math.Abs(nfPctSum - 100.0) < 0.2, $"chain[{idx}] NF contribution sum = {nfPctSum:F3}% (NF={sum.TotalNfDb:F3})");

            double iip3PctSum = eval.Stages.Sum(s => s.Iip3ContributionPct);
            if (sum.TotalIip3Dbm.HasValue)
                TestHarness.Assert(Math.Abs(iip3PctSum - 100.0) < 0.2, $"chain[{idx}] IIP3 contribution sum = {iip3PctSum:F3}%");
            else
                TestHarness.AssertNear(iip3PctSum, 0.0, 1e-6, $"chain[{idx}] null IIP3 share must be 0");

            foreach (var sr in eval.Stages)
            {
                AssertFinite(sr.PoutDbm, $"chain[{idx}].S{sr.Index}.PoutDbm");
                AssertFinite(sr.PoutLinearDbm, $"chain[{idx}].S{sr.Index}.PoutLinearDbm");
                TestHarness.Assert(sr.PoutDbm <= sr.PoutLinearDbm + 1e-6,
                    $"chain[{idx}].S{sr.Index} compressed Pout ({sr.PoutDbm}) exceeded PoutLinear ({sr.PoutLinearDbm})");
            }

            bool passiveOnly = eval.Stages.All(s => s.Bypassed || s.Kind.IsPassive());
            if (passiveOnly)
                TestHarness.Assert(sum.TotalGainDb <= 1e-6, $"chain[{idx}] passive-only gain {sum.TotalGainDb} > 0");

            // Sweeps & S-params & Specs & Brief blocks
            var (segs, _) = SParamEngine.EvaluateAllSegments(proj, eval, s2pMap, 17);
            foreach (var (_, sp) in segs)
            {
                foreach (var pt in sp.Points)
                {
                    AssertFinite(pt.S21Db, $"chain[{idx}].S21Db");
                    AssertFinite(pt.S11Db, $"chain[{idx}].S11Db");
                    AssertFinite(pt.GroupDelayNs, $"chain[{idx}].GD");
                    if (passiveOnly)
                    {
                        TestHarness.Assert(pt.S21Db <= 0.05, $"chain[{idx}] passive S21Db={pt.S21Db} > 0");
                        double g11 = Math.Sqrt(pt.S11Re * pt.S11Re + pt.S11Im * pt.S11Im);
                        double g22 = Math.Sqrt(pt.S22Re * pt.S22Re + pt.S22Im * pt.S22Im);
                        TestHarness.Assert(g11 <= 1.001 && g22 <= 1.001, $"chain[{idx}] passive |Sii|>1: {g11}, {g22}");
                    }
                }
            }

            var pinSweep = CascadeEngine.SweepInputPower(proj, -100.0, 20.0, 9, s2pMap);
            TestHarness.Assert(pinSweep.All(p => double.IsFinite(p.PoutCompressedDbm) && double.IsFinite(p.PoutLinearDbm)), $"chain[{idx}] PinSweep finite");

            double fStart = Math.Max(proj.Config.CenterFreqMhz * 0.8, 0.002);
            double fStop = Math.Max(proj.Config.CenterFreqMhz * 1.2, fStart + 0.002);
            var fSweep = CascadeEngine.SweepFrequency(proj, fStart, fStop, 7, s2pMap);
            TestHarness.Assert(fSweep.All(p => double.IsFinite(p.TotalGainDb) && double.IsFinite(p.TotalNfDb)), $"chain[{idx}] FreqSweep finite");

            var specs = CascadeEngine.EvaluateSpecCompliance(proj, eval, 1.5);
            TestHarness.Assert(specs.All(c => !c.ActualText.Contains("NaN") && !c.MarginText.Contains("NaN")), $"chain[{idx}] SpecCompliance NaN-free");

            var brief = CascadeEngine.BuildBriefBlocks(eval);
            TestHarness.Assert(brief.All(b => double.IsFinite(b.BlockGainDb) && double.IsFinite(b.BlockNfDb)), $"chain[{idx}] BriefBlocks finite");

            // Mixers -> Spur + WhatIF + PhaseNoise
            int mixIdx = proj.Stages.FindIndex((st) => st.Mixer != null);
            if (mixIdx >= 0 && !eval.Stages[mixIdx].Bypassed)
            {
                var sc = SpurAnalysisConfig.FromChainMixer(proj, eval, mixIdx);
                if (sc != null)
                {
                    var sres = SpurEngine.AnalyzeSpurs(sc, includeCleanWindows: idx % 4 == 0);
                    TestHarness.Assert(sres.InBandSpurs.All(x => double.IsFinite(x.LevelDbc)), $"chain[{idx}] Spurs finite");
                    if (idx % 5 == 0)
                    {
                        double wiLo = Math.Max(sc.IfCenterMhz * 0.5, 0.1);
                        double wiHi = Math.Max(sc.IfCenterMhz * 1.5, wiLo + 2.0);
                        var wi = SpurEngine.RunWhatIfScan(sc, wiLo, wiHi, thresholdDbc: -65.0, numBins: 15);
                        TestHarness.Assert(wi.Bins.All(b => double.IsFinite(b.WorstSpurDbc)), $"chain[{idx}] WhatIF finite");
                    }
                }
            }

            if (idx % 8 == 0)
            {
                var mc = MonteCarloEngine.Run(proj, new MonteCarloConfig { Iterations = 25, Seed = (ulong)(idx + 1) }, s2pMap);
                AssertFinite(mc.YieldPct, $"chain[{idx}].MC.YieldPct");
                AssertFinite(mc.Gain.Mean, $"chain[{idx}].MC.Gain.Mean");
                AssertFinite(mc.Nf.Mean, $"chain[{idx}].MC.Nf.Mean");
            }
        }
    }

    private static void TestExportsWithSpecialCharsAndExtremeChains()
    {
        string tmp = CreateWorkTempDir("exports");
        try
        {
            var rng = new Random(991122);
            for (int k = 0; k < 12; k++)
            {
                var proj = GenerateRandomChain(rng, k * 13, out var s2pMap);
                // Inject XML, HTML, CSV formula & Unicode stress characters
                proj.Config.Name = $"RX<A&B> \"Test\" 'C' =CMD() #{k}";
                proj.Config.Author = "<Author & Co.>";
                proj.Config.DesignNotes = "Line1 <script>&\"'\nLine2 =SUM(A1:A2)";
                if (proj.Stages.Count > 0)
                {
                    proj.Stages[0].Name = "LNA <1&2> \"X\"";
                    proj.Stages[0].Group = "前端 & 预选 <A>";
                    proj.Stages[0].PartNumber = "=HMC+1&2";
                }

                var eval = CascadeEngine.EvaluateChain(proj, s2pMap);

                // 1. Validate Brief & Detailed SVG + Draw.io XML with strict XML parser
                string briefSvg = DiagramExporter.RenderBriefDiagramSvg(proj, eval);
                string detSvg = DiagramExporter.RenderDetailedDiagramSvg(proj, eval);
                string drawio = DiagramExporter.RenderDrawioXml(proj, eval, detailed: k % 2 == 0);
                XDocument.Parse(briefSvg);
                XDocument.Parse(detSvg);
                XDocument.Parse(drawio);
                TestHarness.Assert(!briefSvg.Contains("NaN") && !detSvg.Contains("NaN") && !briefSvg.Contains("— dBm") && !detSvg.Contains("— dBm"),
                    $"SVG[{k}] contained NaN or '— dBm'");

                // 2. Validate Excel XLSX — EVERY .xml entry inside the OOXML zip must parse cleanly!
                string xlsx = Path.Combine(tmp, $"fuzz_{k}.xlsx");
                ExcelExporter.ExportWorkbookXlsx(xlsx, proj, eval, s2pMap);
                using (var zip = ZipFile.OpenRead(xlsx))
                {
                    foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
                    {
                        using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
                        string xml = sr.ReadToEnd();
                        XDocument.Parse(xml);
                        TestHarness.Assert(!xml.Contains(">NaN<") && !xml.Contains(">Infinity<"), $"XLSX[{k}]/{entry.FullName} leaked NaN/Infinity");
                    }
                }

                // 3. Validate Word DOCX — EVERY .xml entry inside the OOXML zip must parse cleanly!
                string docx = Path.Combine(tmp, $"fuzz_{k}.docx");
                WordReportExporter.ExportProposalDocx(docx, proj, eval, s2pMap);
                using (var zip = ZipFile.OpenRead(docx))
                {
                    foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
                    {
                        using var sr = new StreamReader(entry.Open(), Encoding.UTF8);
                        string xml = sr.ReadToEnd();
                        XDocument.Parse(xml);
                        TestHarness.Assert(!xml.Contains("NaN") && !xml.Contains("— dBm"), $"DOCX[{k}]/{entry.FullName} leaked NaN or '— dBm'");
                    }
                }

                // 4. Validate HTML report + JSON roundtrip
                string html = Path.Combine(tmp, $"fuzz_{k}.html");
                ReportExporter.ExportReviewReportHtml(html, proj, eval, s2pMap);
                string htmlTxt = File.ReadAllText(html, Encoding.UTF8);
                TestHarness.Assert(!htmlTxt.Contains("<script>", StringComparison.OrdinalIgnoreCase), $"HTML[{k}] unescaped <script> tag!");
                TestHarness.Assert(!htmlTxt.Contains("NaN dB") && !htmlTxt.Contains("— dBm"), $"HTML[{k}] leaked NaN or '— dBm'");

                string rfp = Path.Combine(tmp, $"fuzz_{k}.rfp.json");
                ProjectStorage.SaveProject(rfp, proj);
                var reloaded = ProjectStorage.LoadProject(rfp);
                var eval2 = CascadeEngine.EvaluateChain(reloaded, s2pMap);
                TestHarness.AssertNear(eval2.Summary.TotalGainDb, eval.Summary.TotalGainDb, 1e-4, $"JSON roundtrip[{k}] gain parity");
                TestHarness.AssertNear(eval2.Summary.TotalNfDb, eval.Summary.TotalNfDb, 1e-4, $"JSON roundtrip[{k}] NF parity");
            }
        }
        finally { TryCleanupDir(tmp); }
    }

    private static void TestTouchstoneAdversarialInputs()
    {
        // Touchstone malformed inputs must throw FormatException (never hang, crash with IndexOutOfRange, or return NaN)
        string[] badInputs =
        [
            "",
            "! comment only\n# GHz S MA R 50\n",
            "# GHz S MA R 50\n1.0 0.1 0.2\n",
            "# GHz Y MA R 50\n1.0 0.1 0 1 0 0 0 0.1 0\n",
            "[Version] 2.0\n[Number of Ports] 4\n# GHz S MA R 50\n1 0 0 0 0 0 0 0 0\n",
            "# GHz S DB R 50\n1.0 NaN 0 0 0 0 0 0 0\n",
            "# GHz S DB R 50\n1.0 0 0 Infinity 0 0 0 0 0\n",
            "# MHz S DB R 50\n1000 0 0 -1500 0 0 0 0 0\n",
            "# MHz S MA R 50\n-10 0.1 0 0.9 0 0.9 0 0.1 0\n",
            "# MHz S MA R 50\n1000 0.1 0 0.9 0 0.9 0 0.1 0\n1000 500 0.1 0 0.2\n"
        ];
        foreach (string bad in badInputs)
        {
            bool threw = false;
            try { Touchstone2Port.Parse("fuzz.s2p", bad); }
            catch (FormatException) { threw = true; }
            TestHarness.Assert(threw, $"Expected FormatException on malformed Touchstone input: {bad.Replace("\n", "\\n")}");
        }

        // Valid Touchstone 2.0 with unequal reference impedances (75 / 50 Ohm), UPPER symmetric, and wrapped lines must produce finite results
        string v2 = """
            [Version] 2.0
            # MHz S MA R 50
            [Number of Ports] 2
            [Two-Port Data Order] 12_21
            [Number of Frequencies] 2
            [Matrix Format] Upper
            [Reference] 75 50
            [Network Data]
            100 0.2 10 0.8 -45 0.15 20
            500 0.25 15 0.75 -90 0.18 30
            [End]
            """;
        var parsed = Touchstone2Port.Parse("v2_unequal.s2p", v2);
        TestHarness.Assert(parsed.Points.Count == 2, "Expected 2 parsed v2 points");
        var sample = parsed.SampleAt(300.0);
        AssertFinite(sample.S11.Real, "v2.S11.Re");
        AssertFinite(sample.S21.Real, "v2.S21.Re");
        AssertFinite(sample.S12.Real, "v2.S12.Re");
        AssertFinite(sample.S22.Real, "v2.S22.Re");
    }
}
