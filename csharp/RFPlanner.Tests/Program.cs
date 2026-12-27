using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using RFPlanner.Tests;

if (args.Length >= 2 && string.Equals(args[0], "--export-examples", StringComparison.OrdinalIgnoreCase))
{
    string outDir = args[1];
    Directory.CreateDirectory(outDir);
    AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);

    var rx = Presets.DualConversion20StageRx();
    rx.Config.DocNumber = "EX-01";
    rx.Config.Author = "RFPlanner Examples";
    rx.Config.DesignNotes = "Standard 2-18 GHz dual-conversion wideband receiver (10 GHz -> 3.6 GHz -> 400 MHz) with 4 operating states (Nominal, High Gain, Strong Signal, Hot +85C).";

    var tx = Presets.DualConversionTx();
    tx.Config.DocNumber = "EX-02";
    tx.Config.Author = "RFPlanner Examples";
    tx.Config.EnableCompressionPropagation = true;
    tx.Config.DesignNotes = "Standard 2-18 GHz dual-upconversion wideband transmitter (400 MHz -> 3.6 GHz -> 10 GHz) with GaN PA, switch filter bank, soft compression, and 3 power states.";

    var limLna = Presets.LimiterLnaFrontEnd();
    limLna.Config.DocNumber = "EX-03";
    limLna.Config.Author = "RFPlanner Examples";
    limLna.Config.EnableCompressionPropagation = true;
    limLna.Config.DesignNotes = "Standard PIN limiter + ultra-low-noise LNA receiver front-end (10 GHz) demonstrating hard limiter clamping (+20 dBm input) protecting downstream LNA MaxPin and Rapp soft compression.";
    if (limLna.States.Count > 1)
    {
        limLna.States[1].Name = "Strong Signal (+20 dBm Limiting)";
        limLna.States[1].InputPowerDbm = 20.0;
    }

    var items = new (string File, ChainProject Proj)[]
    {
        ("01_rx_dual_conversion_2_18ghz.rfp.json", rx),
        ("02_tx_dual_conversion_upconverter.rfp.json", tx),
        ("03_limiter_lna_front_end.rfp.json", limLna)
    };
    foreach (var (file, proj) in items)
    {
        string path = Path.Combine(outDir, file);
        ProjectStorage.SaveProject(path, proj);
        Console.WriteLine($"=== {file} ({proj.Stages.Count} stages, {proj.States.Count} states, {proj.Config.Direction}) ===");
        for (int si = 0; si < proj.States.Count; si++)
        {
            var ev = CascadeEngine.EvaluateState(proj, si);
            var s = ev.Summary;
            bool clamped = ev.Stages.Any(st => st.LimiterClamped);
            Console.WriteLine($"  State[{si}] {s.ActiveStateName}: Pin={s.EffectivePinDbm:F1} dBm | Fin={s.EffectiveFreqMhz:F0} -> Fout={s.FinalFreqMhz:F0} MHz | Gain={s.TotalGainDb:+0.00;-0.00;0.00} dB | NF={s.TotalNfDb:F2} dB | IIP3={s.TotalIip3Dbm:F2} | OIP3={s.TotalOip3Dbm:F2} | OP1dB={s.TotalOp1dbDbm:F2} | Pout={s.OutputPowerDbm:+0.00;-0.00;0.00} dBm | SFDR={s.SfdrDb:F1} dB | Sens={s.SensitivityDbm:F1} dBm | PAE={s.PaePct:F1}% | DC={s.TotalDcPowerW:F2} W | Clamped={clamped} | Warns={s.WarningCount}");
        }
    }
    return 0;
}

// Pin deterministic ZhHans baseline for legacy Chinese regression tests on non-Chinese CI runners (e.g. GitHub Actions en-US).
// LocalizationTests explicitly tests System culture auto-resolution (zh-CN / en-US / de-DE / ja-JP) and full English mode.
AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);

Console.WriteLine("Running RFPlanner.Core Golden RF Physics & Export Tests...");
CorePhysicsTests.RunAll();
LibraryAndStorageTests.RunAll();
PhysicsAndExportTests.RunAll();
SpurAndWhatIfTests.RunAll();
DiagramAndFilterTests.RunAll();
AuditRegressionTests.RunAll();
CoreAuditFixesTests.RunAll();
Batch1PhysicsRegressionTests.RunAll();
Batch2StorageAndSafetyTests.RunAll();
Batch3ExportAndCatalogTests.RunAll();
Batch5DeepAuditTests.RunAll();
Batch6MechanismAuditTests.RunAll();
Batch7DeepAuditTests.RunAll();
Batch8DeepAuditTests.RunAll();
Batch9To11CodexAuditTests.RunAll();
Batch12To14DeepAuditTests.RunAll();
Batch15To17DeepAuditTests.RunAll();
Cycle3AdversarialFuzzTests.RunAll();
Batch18To21Cycle3Tests.RunAll();
Cycle4FormulaAndEngineTests.RunAll();
Cycle5CoreAndFuzzTests.RunAll();
Cycle6CoreAndExporterTests.RunAll();
Cycle7CoreAndStorageTests.RunAll();
Cycle8FinalSweepTests.RunAll();
Batch47To49UiCoreTests.RunAll();
LoInjectionAdvisorTests.RunAll();
V110TxAndPhysicsTests.RunAll();
TransmissionLineTests.RunAll();
V120BlockerAndLibraryTests.RunAll();
V121MathAuditTests.RunAll();
V121EngineeringAndSecurityTests.RunAll();
V121ChartsAndEvmAuditTests.RunAll();
V122EnhancementsTests.RunAll();
V130SystemEngineeringTests.RunAll();
ImpedanceMatchTests.RunAll();
LocalizationTests.RunAll();

Console.WriteLine($"\nSummary: {TestHarness.Passed} passed, {TestHarness.Failed} failed.");
return TestHarness.Failed == 0 ? 0 : 1;

namespace RFPlanner.Tests
{
    internal static class TestHarness
    {
        public static int Passed { get; private set; }
        public static int Failed { get; private set; }

        public static void RunTest(string name, Action test)
        {
            try
            {
                test();
                Console.WriteLine($"  [PASS] {name}");
                Passed++;
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
                Console.ResetColor();
                Failed++;
            }
        }

        public static void Assert(bool cond, string msg = "Assertion failed")
        {
            if (!cond) throw new Exception(msg);
        }

        public static void AssertNear(double actual, double expected, double tol, string label = "")
        {
            if (!double.IsFinite(actual) || !double.IsFinite(expected) || !double.IsFinite(tol) || tol < 0.0)
                throw new Exception($"{label}: non-finite or invalid AssertNear(actual={actual}, expected={expected}, tol={tol})");
            if (Math.Abs(actual - expected) > tol)
                throw new Exception($"{label}: expected {expected} ± {tol}, got {actual}");
        }

        public static ChainProject TwoStageGolden(Iip3Method method) => new()
        {
            Config = new SystemConfig
            {
                Name = "Golden 2-Stage",
                InputPowerDbm = -60.0,
                CenterFreqMhz = 1000.0,
                BandwidthMhz = 1.0,
                TemperatureK = CascadeEngine.T0Kelvin,
                RequiredSnrDb = 10.0,
                Iip3Method = method
            },
            Stages = new List<Stage>
            {
                new() { Id = "1", Group = "RF", Name = "LNA", PartNumber = "LNA1", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 3.0, Oip3Dbm = 25.0, Oip2Dbm = 50.0, Op1dbDbm = 15.0, VswrIn = 1.4, VswrOut = 1.4 },
                new() { Id = "2", Group = "RF", Name = "AMP2", PartNumber = "AMP2", Kind = StageKind.Amplifier, GainDb = 10.0, NfDb = 10.0, Oip3Dbm = 30.0, Oip2Dbm = 60.0, Op1dbDbm = 20.0, VswrIn = 1.4, VswrOut = 1.4 }
            }
        };
    }
}
