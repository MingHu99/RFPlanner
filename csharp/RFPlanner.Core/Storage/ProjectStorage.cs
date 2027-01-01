using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Storage;

public static class ProjectStorage
{
    internal const int LegacyAdcStageKindValue = 11;

    /// <summary>
    /// Lenient JSON converter for <see cref="StageKind"/> so ancient projects/databases containing
    /// the retired <c>"Adc"</c> (11) or out-of-range integer values deserialize cleanly and can be
    /// safely downgraded or filtered at load boundaries instead of throwing <see cref="JsonException"/>.
    /// </summary>
    private sealed class LenientStageKindConverter : JsonConverter<StageKind>
    {
        public override StageKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int num))
                return (StageKind)num;
            if (reader.TokenType == JsonTokenType.String)
            {
                string? raw = reader.GetString()?.Trim();
                if (string.Equals(raw, "Adc", StringComparison.OrdinalIgnoreCase))
                    return (StageKind)LegacyAdcStageKindValue;
                if (!string.IsNullOrEmpty(raw) && Enum.TryParse<StageKind>(raw, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
                    return parsed;
                if (!string.IsNullOrEmpty(raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                    return (StageKind)n;
                return (StageKind)999;
            }
            return StageKind.Amplifier;
        }

        public override void Write(Utf8JsonWriter writer, StageKind value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(value.ToString());
        }
    }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        Converters = { new LenientStageKindConverter(), new JsonStringEnumConverter() }
    };

    public static void SaveProject(string path, ChainProject project)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string json = JsonSerializer.Serialize(project, JsonOptions);
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    public static ChainProject LoadProject(string path)
    {
        string json = File.ReadAllText(path, Encoding.UTF8);
        var proj = JsonSerializer.Deserialize<ChainProject>(json, JsonOptions)
            ?? throw new InvalidDataException(Pick("无法解析工程文件 (.rfp.json)", "Unable to parse project file (.rfp.json)"));
        return SanitizeLoadedProject(proj);
    }

    private static ChainProject SanitizeLoadedProject(ChainProject proj)
    {
        proj.Config ??= new SystemConfig();
        proj.Config.Name ??= Pick("新建射频链路", "New RF Chain");
        proj.Config.DocNumber ??= "";
        proj.Config.DocRevision ??= "V1.0";
        proj.Config.Author ??= "";
        proj.Config.DesignNotes ??= "";
        if (!Enum.IsDefined(proj.Config.Direction)) proj.Config.Direction = ChainDirection.Receive;
        if (!Enum.IsDefined(proj.Config.Iip3Method)) proj.Config.Iip3Method = Iip3Method.CoherentVoltage;

        proj.Stages ??= new List<Stage>();
        proj.Stages.RemoveAll(s => s == null);
        // Safely retire legacy ADC stages from ancient .rfp.json files without failing load.
        int removedLegacyAdc = proj.Stages.RemoveAll(s => (int)s.Kind == LegacyAdcStageKindValue);
        if (removedLegacyAdc > 0 && proj.Stages.Count == 0)
            proj.Stages.Add(Stage.DefaultForKind(StageKind.Cable, "s-thru"));
        proj.States ??= new List<OperatingState>();
        proj.States.RemoveAll(s => s == null);

        if (!double.IsFinite(proj.Config.CenterFreqMhz) || proj.Config.CenterFreqMhz <= 0.0)
            proj.Config.CenterFreqMhz = 10000.0;
        if (!double.IsFinite(proj.Config.BandwidthMhz) || proj.Config.BandwidthMhz <= 0.0)
            proj.Config.BandwidthMhz = 500.0;
        if (!double.IsFinite(proj.Config.TemperatureK) || proj.Config.TemperatureK < 1.0)
            proj.Config.TemperatureK = CascadeEngine.DefaultAmbientTempK;
        if (!double.IsFinite(proj.Config.InputPowerDbm))
            proj.Config.InputPowerDbm = -55.0;
        if (!double.IsFinite(proj.Config.RequiredSnrDb))
            proj.Config.RequiredSnrDb = 10.0;
        static double? SanOpt(double? v) => v.HasValue && double.IsFinite(v.Value) ? v : null;
        proj.Config.WorkFrequencyStartMhz = SanOpt(proj.Config.WorkFrequencyStartMhz);
        proj.Config.WorkFrequencyStopMhz = SanOpt(proj.Config.WorkFrequencyStopMhz);
        proj.Config.MinInputPowerDbm = SanOpt(proj.Config.MinInputPowerDbm);
        proj.Config.TypicalInputPowerDbm = SanOpt(proj.Config.TypicalInputPowerDbm);
        proj.Config.MaxInputPowerDbm = SanOpt(proj.Config.MaxInputPowerDbm);
        proj.Config.MinTemperatureC = SanOpt(proj.Config.MinTemperatureC);
        proj.Config.MaxTemperatureC = SanOpt(proj.Config.MaxTemperatureC);
        proj.Config.ReferenceImpedanceOhm = SanOpt(proj.Config.ReferenceImpedanceOhm);
        if (proj.Config.ReferenceImpedanceOhm <= 0) proj.Config.ReferenceImpedanceOhm = null;
        if (proj.Config.WorkFrequencyStartMhz <= 0 || proj.Config.WorkFrequencyStopMhz <= 0 ||
            proj.Config.WorkFrequencyStartMhz >= proj.Config.WorkFrequencyStopMhz)
            proj.Config.WorkFrequencyStartMhz = proj.Config.WorkFrequencyStopMhz = null;
        if (proj.Config.MinInputPowerDbm > proj.Config.MaxInputPowerDbm)
            proj.Config.MinInputPowerDbm = proj.Config.MaxInputPowerDbm = null;
        if (proj.Config.MinTemperatureC < -272.15 || proj.Config.MaxTemperatureC < -272.15 ||
            proj.Config.MinTemperatureC > proj.Config.MaxTemperatureC)
            proj.Config.MinTemperatureC = proj.Config.MaxTemperatureC = null;
        proj.Config.TargetMinGainDb = SanOpt(proj.Config.TargetMinGainDb);
        proj.Config.TargetMaxGainDb = SanOpt(proj.Config.TargetMaxGainDb);
        if (proj.Config.TargetMinGainDb.HasValue && proj.Config.TargetMaxGainDb.HasValue
            && proj.Config.TargetMinGainDb.Value > proj.Config.TargetMaxGainDb.Value)
        {
            (proj.Config.TargetMinGainDb, proj.Config.TargetMaxGainDb) = (proj.Config.TargetMaxGainDb, proj.Config.TargetMinGainDb);
        }
        proj.Config.TargetMaxGainFlatnessDb = SanOpt(proj.Config.TargetMaxGainFlatnessDb);
        if (proj.Config.TargetMaxGainFlatnessDb < 0.0) proj.Config.TargetMaxGainFlatnessDb = null;
        if (proj.Config.BandSpecRules != null)
        {
            proj.Config.BandSpecRules.RemoveAll(r => r == null
                || !double.IsFinite(r.FreqStartMhz) || !double.IsFinite(r.FreqStopMhz)
                || r.FreqStartMhz <= 0.0 || r.FreqStopMhz <= 0.0
                || Math.Abs(r.FreqStopMhz - r.FreqStartMhz) <= 1e-9);
            foreach (var r in proj.Config.BandSpecRules)
            {
                r.Id = string.IsNullOrWhiteSpace(r.Id) ? Guid.NewGuid().ToString("N")[..6] : r.Id;
                r.Name ??= "";
                if (r.FreqStartMhz > r.FreqStopMhz) (r.FreqStartMhz, r.FreqStopMhz) = (r.FreqStopMhz, r.FreqStartMhz);
                r.MinGainDb = SanOpt(r.MinGainDb);
                r.MaxGainDb = SanOpt(r.MaxGainDb);
                if (r.MinGainDb.HasValue && r.MaxGainDb.HasValue && r.MinGainDb.Value > r.MaxGainDb.Value)
                    (r.MinGainDb, r.MaxGainDb) = (r.MaxGainDb, r.MinGainDb);
                r.MaxFlatnessDb = SanOpt(r.MaxFlatnessDb);
                if (r.MaxFlatnessDb < 0.0) r.MaxFlatnessDb = null;
                r.MaxNfDb = SanOpt(r.MaxNfDb);
                if (r.MaxNfDb < 0.0) r.MaxNfDb = null;
                r.MinIip3Dbm = SanOpt(r.MinIip3Dbm);
                r.MinOip3Dbm = SanOpt(r.MinOip3Dbm);
                r.MinOp1dbDbm = SanOpt(r.MinOp1dbDbm);
                r.MinPoutDbm = SanOpt(r.MinPoutDbm);
                r.MinSfdrDb = SanOpt(r.MinSfdrDb);
            }
        }
        proj.Config.TargetMaxNfDb = SanOpt(proj.Config.TargetMaxNfDb);
        proj.Config.TargetMinOp1dbDbm = SanOpt(proj.Config.TargetMinOp1dbDbm);
        proj.Config.TargetMinPoutDbm = SanOpt(proj.Config.TargetMinPoutDbm);
        proj.Config.TargetMinIip3Dbm = SanOpt(proj.Config.TargetMinIip3Dbm);
        proj.Config.TargetMinOip3Dbm = SanOpt(proj.Config.TargetMinOip3Dbm);
        proj.Config.TargetMinSfdrDb = SanOpt(proj.Config.TargetMinSfdrDb);
        proj.Config.TargetMaxVswr = SanOpt(proj.Config.TargetMaxVswr);
        proj.Config.TargetMaxDcPowerW = SanOpt(proj.Config.TargetMaxDcPowerW);
        proj.Config.TargetMaxSpurDbc = SanOpt(proj.Config.TargetMaxSpurDbc);
        proj.Config.MirrorInterfererDbm = SanOpt(proj.Config.MirrorInterfererDbm);
        proj.Config.MirrorWantedSignalDbm = SanOpt(proj.Config.MirrorWantedSignalDbm);
        proj.Config.MirrorAllowedDbc = SanOpt(proj.Config.MirrorAllowedDbc);
        proj.Config.MirrorIntrinsicRejectionDb = SanOpt(proj.Config.MirrorIntrinsicRejectionDb);

        // Guarantee non-empty, unique Stage.Id values & sanitize nested sub-models
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < proj.Stages.Count; i++)
        {
            var st = proj.Stages[i];
            if (string.IsNullOrWhiteSpace(st.Id) || !seenIds.Add(st.Id))
            {
                string nextId = $"s-{Guid.NewGuid().ToString("N")[..8]}";
                while (!seenIds.Add(nextId))
                    nextId = $"s-{Guid.NewGuid().ToString("N")[..8]}";
                st.Id = nextId;
            }
            if (!Enum.IsDefined(st.Kind)) st.Kind = StageKind.Amplifier;
            if (st.FilterType.HasValue && !Enum.IsDefined(st.FilterType.Value)) st.FilterType = null;
            if (st.SplitterType.HasValue && !Enum.IsDefined(st.SplitterType.Value)) st.SplitterType = null;
            if (st.SwitchType.HasValue && !Enum.IsDefined(st.SwitchType.Value)) st.SwitchType = null;
            if (st.AttenuatorType.HasValue && !Enum.IsDefined(st.AttenuatorType.Value)) st.AttenuatorType = null;
            SanitizeStageV130Fields(st);

            st.Group ??= "";
            st.Name ??= st.Kind.DisplayName();
            st.PartNumber ??= "";
            st.Vendor ??= "";
            if (!double.IsFinite(st.GainDb)) st.GainDb = 0.0;
            if (!double.IsFinite(st.NfDb) || st.NfDb < 0.0) st.NfDb = 0.0;
            if (!double.IsFinite(st.VswrIn) || st.VswrIn < 1.0) st.VswrIn = 1.5;
            if (!double.IsFinite(st.VswrOut) || st.VswrOut < 1.0) st.VswrOut = 1.5;
            if (!double.IsFinite(st.GainTolDb) || st.GainTolDb < 0.0) st.GainTolDb = 0.0;
            if (!double.IsFinite(st.NfTolDb) || st.NfTolDb < 0.0) st.NfTolDb = 0.0;
            if (!double.IsFinite(st.Oip3TolDb) || st.Oip3TolDb < 0.0) st.Oip3TolDb = 0.0;
            if (st.Oip3Dbm.HasValue && !double.IsFinite(st.Oip3Dbm.Value)) st.Oip3Dbm = null;
            if (st.Oip2Dbm.HasValue && !double.IsFinite(st.Oip2Dbm.Value)) st.Oip2Dbm = null;
            if (st.Op1dbDbm.HasValue && !double.IsFinite(st.Op1dbDbm.Value)) st.Op1dbDbm = null;
            if (st.MaxPinDbm.HasValue && !double.IsFinite(st.MaxPinDbm.Value)) st.MaxPinDbm = null;

            st.FilterStopbandBands ??= new List<FilterStopbandSpec>();
            st.FilterStopbandBands.RemoveAll(b => b == null);

            if (st.Kind == StageKind.Mixer)
            {
                st.Mixer ??= new MixerSpec();
                if (!Enum.IsDefined(st.Mixer.Mode)) st.Mixer.Mode = MixerMode.HighSideDown;
                if (!Enum.IsDefined(st.Mixer.NfMode)) st.Mixer.NfMode = MixerNfMode.Ssb;
                if (!double.IsFinite(st.Mixer.LoFreqMhz) || st.Mixer.LoFreqMhz <= 0.0) st.Mixer.LoFreqMhz = 11200.0;
                if (!double.IsFinite(st.Mixer.TargetIfMhz) || st.Mixer.TargetIfMhz <= 0.0) st.Mixer.TargetIfMhz = 1200.0;
                if (st.Mixer.SpurTable != null)
                {
                    st.Mixer.SpurTable.CustomOverrides ??= new Dictionary<string, double>();
                    if (!Enum.IsDefined(st.Mixer.SpurTable.Preset)) st.Mixer.SpurTable.Preset = MixerSpurTablePreset.Level13DoubleBalanced;
                    if (!Enum.IsDefined(st.Mixer.SpurTable.BasePreset)) st.Mixer.SpurTable.BasePreset = MixerSpurTablePreset.Level13DoubleBalanced;
                }
            }
            else if (st.Mixer != null)
            {
                st.Mixer = null;
            }

            // VVA curve sanitization already applied via SanitizeStageV130Fields(st) above; ensure ControlVoltageV is finite after GainDb sanitize.
            if (st.Kind == StageKind.Attenuator && st.EffectiveAttenuatorType() == AttenuatorType.Vva && st.VvaCurve != null)
            {
                if (!double.IsFinite(st.VvaCurve.ControlVoltageV))
                    st.VvaCurve.ControlVoltageV = st.VvaCurve.SolveVoltageForAttenDb(Math.Max(-st.GainDb, 0.0));
            }

            if (st.Kind == StageKind.SwitchFilterBank)
            {
                st.FilterBank ??= FilterBankSpec.DefaultBroadband4Band();
                st.FilterBank.Channels ??= new List<FilterBankChannel>();
                st.FilterBank.Channels.RemoveAll(c => c == null);
                if (st.FilterBank.Channels.Count > 0)
                    st.FilterBank.ActiveChannel = Math.Clamp(st.FilterBank.ActiveChannel, 0, st.FilterBank.Channels.Count - 1);
                foreach (var ch in st.FilterBank.Channels)
                {
                    ch.Name ??= "";
                    if (!Enum.IsDefined(ch.FilterType)) ch.FilterType = FilterType.BandPass;
                    if (!double.IsFinite(ch.FreqStartMhz) || ch.FreqStartMhz < 0.0) ch.FreqStartMhz = 0.0;
                    if (!double.IsFinite(ch.FreqStopMhz) || ch.FreqStopMhz < 0.0) ch.FreqStopMhz = 0.0;
                    if (!double.IsFinite(ch.InsertionLossDb) || ch.InsertionLossDb < 0.0) ch.InsertionLossDb = 2.0;
                    if (!double.IsFinite(ch.RejectionDb) || ch.RejectionDb < 0.0) ch.RejectionDb = 50.0;
                    if (!double.IsFinite(ch.PassbandRippleDb) || ch.PassbandRippleDb < 0.0) ch.PassbandRippleDb = 0.0;
                    if (!double.IsFinite(ch.BandEdgeLossDb) || ch.BandEdgeLossDb < 0.0) ch.BandEdgeLossDb = 0.0;
                    if (ch.FilterOrder < 1 || ch.FilterOrder > 25) ch.FilterOrder = 5;
                    if (!double.IsFinite(ch.VswrIn) || ch.VswrIn < 1.0) ch.VswrIn = 1.6;
                    if (!double.IsFinite(ch.VswrOut) || ch.VswrOut < 1.0) ch.VswrOut = 1.6;
                    ch.StopbandBands ??= new List<FilterStopbandSpec>();
                    ch.StopbandBands.RemoveAll(b => b == null);
                }
            }
        }

        if (proj.NextIdSeq < 0) proj.NextIdSeq = 0;
        var seenStateIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in proj.States)
        {
            if (string.IsNullOrWhiteSpace(state.Id) || !seenStateIds.Add(state.Id))
            {
                string freshStateId;
                do { freshStateId = $"st-{Guid.NewGuid().ToString("N")[..6]}"; }
                while (!seenStateIds.Add(freshStateId));
                state.Id = freshStateId;
            }
            state.Name ??= Pick("工况", "State");
            state.StageGainDeltas ??= new Dictionary<string, double>();
            state.StageNfDeltas ??= new Dictionary<string, double>();
            state.StageBypassOverrides ??= new Dictionary<string, bool>();
            state.StageChannelOverrides ??= new Dictionary<string, int>();
            state.StageLoOverrides ??= new Dictionary<string, double>();
            foreach (var k in state.StageGainDeltas.Where(kv => !seenIds.Contains(kv.Key) || !double.IsFinite(kv.Value)).Select(kv => kv.Key).ToList())
                state.StageGainDeltas.Remove(k);
            foreach (var k in state.StageNfDeltas.Where(kv => !seenIds.Contains(kv.Key) || !double.IsFinite(kv.Value)).Select(kv => kv.Key).ToList())
                state.StageNfDeltas.Remove(k);
            foreach (var k in state.StageBypassOverrides.Keys.Where(k => !seenIds.Contains(k)).ToList())
                state.StageBypassOverrides.Remove(k);
            foreach (var k in state.StageChannelOverrides.Keys.Where(k => !seenIds.Contains(k)).ToList())
                state.StageChannelOverrides.Remove(k);
            foreach (var k in state.StageLoOverrides.Where(kv => !seenIds.Contains(kv.Key) || !double.IsFinite(kv.Value) || kv.Value <= 0.0).Select(kv => kv.Key).ToList())
                state.StageLoOverrides.Remove(k);
            if (state.InputPowerDbm.HasValue && !double.IsFinite(state.InputPowerDbm.Value)) state.InputPowerDbm = null;
            if (state.CenterFreqMhz.HasValue && (!double.IsFinite(state.CenterFreqMhz.Value) || state.CenterFreqMhz.Value <= 0.0)) state.CenterFreqMhz = null;
            if (state.BandwidthMhz.HasValue && (!double.IsFinite(state.BandwidthMhz.Value) || state.BandwidthMhz.Value <= 0.0)) state.BandwidthMhz = null;
            if (state.TemperatureK.HasValue && (!double.IsFinite(state.TemperatureK.Value) || state.TemperatureK.Value < 1.0)) state.TemperatureK = null;
        }

        if (proj.MonteCarlo != null)
        {
            var mc = proj.MonteCarlo;
            if (!Enum.IsDefined(mc.Distribution)) mc.Distribution = McDistribution.Gaussian;
            mc.Iterations = Math.Clamp(mc.Iterations <= 0 ? 3000 : mc.Iterations, 100, 20000);
            if (mc.Seed == 0) mc.Seed = 20261211;
            mc.TargetMinGainDb = SanOpt(mc.TargetMinGainDb);
            mc.TargetMaxNfDb = SanOpt(mc.TargetMaxNfDb);
            if (mc.TargetMaxNfDb < 0.0) mc.TargetMaxNfDb = null;
            mc.TargetMinIip3Dbm = SanOpt(mc.TargetMinIip3Dbm);
            mc.TargetMinOip3Dbm = SanOpt(mc.TargetMinOip3Dbm);
            mc.TargetMinPoutDbm = SanOpt(mc.TargetMinPoutDbm);
            mc.TargetMinOp1dbDbm = SanOpt(mc.TargetMinOp1dbDbm);
        }

        if (proj.PhaseNoiseProfiles != null)
        {
            proj.PhaseNoiseProfiles.RemoveAll(p => p == null);
            foreach (var pn in proj.PhaseNoiseProfiles)
            {
                if (!double.IsFinite(pn.CarrierFreqMhz) || pn.CarrierFreqMhz <= 0.0) pn.CarrierFreqMhz = 10000.0;
                pn.MultiplierN = double.IsFinite(pn.MultiplierN) && pn.MultiplierN > 0.0 ? Math.Clamp(pn.MultiplierN, 0.1, 128.0) : 1.0;
                pn.IntStartHz = double.IsFinite(pn.IntStartHz) && pn.IntStartHz > 0.0 ? Math.Clamp(pn.IntStartHz, 10.0, 5_000_000.0) : 1000.0;
                pn.IntStopHz = double.IsFinite(pn.IntStopHz) && pn.IntStopHz > pn.IntStartHz ? Math.Clamp(pn.IntStopHz, pn.IntStartHz * 1.1, 100_000_000.0) : Math.Max(10_000_000.0, pn.IntStartHz * 10.0);
                if (!double.IsFinite(pn.BlockerPowerDbm)) pn.BlockerPowerDbm = -20.0;
                pn.BlockerOffsetKhz = double.IsFinite(pn.BlockerOffsetKhz) && pn.BlockerOffsetKhz > 0.0 ? Math.Clamp(pn.BlockerOffsetKhz, 0.1, 1_000_000.0) : 1000.0;
                pn.BlockerRejectionDb = double.IsFinite(pn.BlockerRejectionDb) ? Math.Clamp(pn.BlockerRejectionDb, 0.0, 120.0) : 0.0;
                if (!double.IsFinite(pn.SignalBwMhz) || pn.SignalBwMhz <= 0.0) pn.SignalBwMhz = proj.Config.BandwidthMhz;
                if (!double.IsFinite(pn.ThermalMdsDbm)) pn.ThermalMdsDbm = -82.0;
                pn.Profile ??= PhaseNoiseConfig.PresetBroadbandFracNPll();
                pn.Profile.RemoveAll(pt => pt == null || !double.IsFinite(pt.OffsetHz) || pt.OffsetHz <= 0.0 || !double.IsFinite(pt.DbcHz));
                if (pn.Profile.Count == 0) pn.Profile = PhaseNoiseConfig.PresetBroadbandFracNPll();
            }
        }

        if (proj.AnalysisSettings != null)
        {
            proj.AnalysisSettings.PinnedCallouts ??= new List<PinnedCalloutRecord>();
            proj.AnalysisSettings.PinnedCallouts.RemoveAll(c => c == null);
            foreach (var c in proj.AnalysisSettings.PinnedCallouts)
            {
                c.ChartKey ??= "";
                c.ChartMode ??= "";
                c.ContextKey ??= "";
                c.AxisUnitSig ??= "";
                c.NormX = double.IsFinite(c.NormX) ? Math.Clamp(c.NormX, 0.0, 1.0) : 0.5;
                c.NormY = double.IsFinite(c.NormY) ? Math.Clamp(c.NormY, 0.0, 1.0) : 0.5;
                c.OffsetX = double.IsFinite(c.OffsetX) ? Math.Clamp(c.OffsetX, -2000.0, 2000.0) : 14.0;
                c.OffsetY = double.IsFinite(c.OffsetY) ? Math.Clamp(c.OffsetY, -2000.0, 2000.0) : -32.0;
                c.Lines ??= new List<PinnedCalloutLine>();
                c.Lines.RemoveAll(l => l == null);
                foreach (var l in c.Lines) { l.Text ??= ""; l.ColorHex ??= ""; }
            }
            if (proj.AnalysisSettings.Blockers != null)
            {
                proj.AnalysisSettings.Blockers.RemoveAll(b => b == null);
                foreach (var b in proj.AnalysisSettings.Blockers)
                {
                    b.Name ??= "";
                    if (!double.IsFinite(b.FreqMhz) || b.FreqMhz <= 0.0) b.FreqMhz = Math.Max(proj.Config.CenterFreqMhz + 200.0, 100.0);
                    if (!double.IsFinite(b.PowerDbm)) b.PowerDbm = -20.0;
                    b.PowerDbm = Math.Clamp(b.PowerDbm, -150.0, 80.0);
                }
            }
            if (proj.AnalysisSettings.ModulationEvm != null)
            {
                var evm = proj.AnalysisSettings.ModulationEvm;
                if (!Enum.IsDefined(evm.Preset)) evm.Preset = ModulationPreset.Qam256Ofdm;
                if (!double.IsFinite(evm.PaprDb)) evm.PaprDb = 10.5;
                evm.PaprDb = Math.Clamp(evm.PaprDb, 0.0, 20.0);
                if (!double.IsFinite(evm.TargetEvmPct) || evm.TargetEvmPct <= 0.0) evm.TargetEvmPct = 3.5;
                if (!double.IsFinite(evm.SourceEvmPct) || evm.SourceEvmPct < 0.0) evm.SourceEvmPct = 0.0;
                if (!double.IsFinite(evm.AmPmDegPerDb) || evm.AmPmDegPerDb < 0.0) evm.AmPmDegPerDb = 1.5;
                if (!double.IsFinite(evm.PnLowOffsetKhz) || evm.PnLowOffsetKhz <= 0.0) evm.PnLowOffsetKhz = 30.0;
            }
        }

        if (proj.Baseline != null)
        {
            proj.Baseline.Name ??= Pick("设计基线", "Baseline");
            proj.Baseline.CreatedUtc ??= "";
            if (!Enum.IsDefined(proj.Baseline.Direction)) proj.Baseline.Direction = proj.Config.Direction;
            if (proj.Baseline.StageCount < 0) proj.Baseline.StageCount = 0;
            if (!double.IsFinite(proj.Baseline.TotalGainDb) || !double.IsFinite(proj.Baseline.TotalNfDb))
            {
                proj.Baseline = null;
            }
            else
            {
                if (!double.IsFinite(proj.Baseline.OutputPowerDbm)) proj.Baseline.OutputPowerDbm = 0.0;
                if (!double.IsFinite(proj.Baseline.TotalDcPowerW) || proj.Baseline.TotalDcPowerW < 0.0) proj.Baseline.TotalDcPowerW = 0.0;
                if (!double.IsFinite(proj.Baseline.TotalBomCost) || proj.Baseline.TotalBomCost < 0.0) proj.Baseline.TotalBomCost = 0.0;
                proj.Baseline.TotalIip3Dbm = SanOpt(proj.Baseline.TotalIip3Dbm);
                proj.Baseline.TotalOip3Dbm = SanOpt(proj.Baseline.TotalOip3Dbm);
                proj.Baseline.TotalOp1dbDbm = SanOpt(proj.Baseline.TotalOp1dbDbm);
                proj.Baseline.TotalEvmPct = SanOpt(proj.Baseline.TotalEvmPct);
                if (proj.Baseline.TotalEvmPct < 0.0) proj.Baseline.TotalEvmPct = null;
            }
        }
        if (proj.Variants != null)
        {
            proj.Variants.RemoveAll(v => v == null || v.Stages == null);
            var seenVarIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in proj.Variants)
            {
                if (string.IsNullOrWhiteSpace(v.Id) || !seenVarIds.Add(v.Id))
                {
                    string nextVarId = $"var-{Guid.NewGuid().ToString("N")[..6]}";
                    while (!seenVarIds.Add(nextVarId))
                        nextVarId = $"var-{Guid.NewGuid().ToString("N")[..6]}";
                    v.Id = nextVarId;
                }
                v.Name = string.IsNullOrWhiteSpace(v.Name) ? Pick("架构方案", "Variant") : v.Name;
                v.Notes ??= "";
                var sub = SanitizeLoadedProject(v.ToStandaloneProject());
                v.Config = sub.Config;
                v.Stages = sub.Stages;
                v.States = sub.States;
                v.ActiveState = sub.ActiveState;
                v.AnalysisSettings = sub.AnalysisSettings;
                v.PhaseNoiseProfiles = sub.PhaseNoiseProfiles;
            }
            if (proj.Variants.Count == 0)
            {
                proj.Variants = null;
                proj.ActiveVariantId = null;
            }
            else if (string.IsNullOrWhiteSpace(proj.ActiveVariantId) || !seenVarIds.Contains(proj.ActiveVariantId))
            {
                proj.ActiveVariantId = proj.Variants[0].Id;
            }
        }
        else
        {
            proj.ActiveVariantId = null;
        }

        if (proj.CustomDiagram != null)
        {
            proj.CustomDiagram.Title ??= "";
            proj.CustomDiagram.Subtitle ??= "";
            proj.CustomDiagram.Nodes ??= new List<DiagramNode>();
            proj.CustomDiagram.Nodes.RemoveAll(n => n == null);
            proj.CustomDiagram.Wires ??= new List<DiagramWire>();
            proj.CustomDiagram.Wires.RemoveAll(w => w == null);
            proj.CustomDiagram.Groups ??= new List<DiagramGroupBox>();
            proj.CustomDiagram.Groups.RemoveAll(g => g == null);
            var seenNodeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in proj.CustomDiagram.Nodes)
            {
                if (string.IsNullOrWhiteSpace(n.Id) || !seenNodeIds.Add(n.Id))
                {
                    string nextNodeId = $"n-{Guid.NewGuid().ToString("N")[..8]}";
                    while (!seenNodeIds.Add(nextNodeId))
                        nextNodeId = $"n-{Guid.NewGuid().ToString("N")[..8]}";
                    n.Id = nextNodeId;
                }
                n.Title ??= "";
                n.Subtitle ??= "";
                n.ParamText ??= "";
                n.Group ??= "";
                if (!Enum.IsDefined(n.Symbol)) n.Symbol = DiagramSymbolKind.SubBlock;
                n.X = double.IsFinite(n.X) ? Math.Clamp(n.X, -50000.0, 50000.0) : 0.0;
                n.Y = double.IsFinite(n.Y) ? Math.Clamp(n.Y, -50000.0, 50000.0) : 0.0;
                n.Width = double.IsFinite(n.Width) ? Math.Clamp(n.Width, 48.0, 2000.0) : 112.0;
                n.Height = double.IsFinite(n.Height) ? Math.Clamp(n.Height, 32.0, 2000.0) : 64.0;
            }
            var seenGroupIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in proj.CustomDiagram.Groups)
            {
                if (string.IsNullOrWhiteSpace(g.Id) || !seenGroupIds.Add(g.Id))
                {
                    string nextGrpId = $"grp-{Guid.NewGuid().ToString("N")[..6]}";
                    while (!seenGroupIds.Add(nextGrpId))
                        nextGrpId = $"grp-{Guid.NewGuid().ToString("N")[..6]}";
                    g.Id = nextGrpId;
                }
                g.Title ??= "";
                g.ColorKey ??= "slate";
                g.X = double.IsFinite(g.X) ? Math.Clamp(g.X, -50000.0, 50000.0) : 0.0;
                g.Y = double.IsFinite(g.Y) ? Math.Clamp(g.Y, -50000.0, 50000.0) : 0.0;
                g.Width = double.IsFinite(g.Width) ? Math.Clamp(g.Width, 80.0, 4000.0) : 220.0;
                g.Height = double.IsFinite(g.Height) ? Math.Clamp(g.Height, 60.0, 4000.0) : 140.0;
            }
            proj.CustomDiagram.Wires.RemoveAll(w =>
                string.IsNullOrWhiteSpace(w.FromNodeId)
                || string.IsNullOrWhiteSpace(w.ToNodeId)
                || !seenNodeIds.Contains(w.FromNodeId)
                || !seenNodeIds.Contains(w.ToNodeId));
            var seenWireIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var w in proj.CustomDiagram.Wires)
            {
                if (string.IsNullOrWhiteSpace(w.Id) || !seenWireIds.Add(w.Id))
                {
                    string nextWireId = $"w-{Guid.NewGuid().ToString("N")[..8]}";
                    while (!seenWireIds.Add(nextWireId))
                        nextWireId = $"w-{Guid.NewGuid().ToString("N")[..8]}";
                    w.Id = nextWireId;
                }
                w.Label ??= "";
                if (!Enum.IsDefined(w.FromPort)) w.FromPort = DiagramPortSide.Right;
                if (!Enum.IsDefined(w.ToPort)) w.ToPort = DiagramPortSide.Left;
                if (!Enum.IsDefined(w.Kind)) w.Kind = DiagramWireKind.RfSignal;
            }
        }

        if (proj.States.Count > 0)
            proj.ActiveState = Math.Clamp(proj.ActiveState, 0, proj.States.Count - 1);
        else
            proj.ActiveState = 0;

        return proj;
    }

    public const int MaxEmbeddedS2pChars = 262_144;

    public static Touchstone2Port LoadTouchstoneFile(string path)
    {
        string text = File.ReadAllText(path, Encoding.UTF8);
        return Touchstone2Port.Parse(Path.GetFileName(path), text);
    }

    /// <summary>
    /// Converts an absolute S2P path into a portable relative path when it lives under the project directory
    /// or the workspace library directory; otherwise returns the original path unchanged.
    /// </summary>
    public static string ToPortableS2pPath(string filePath, string? projectDir = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return filePath;
        if (!Path.IsPathRooted(filePath)) return filePath.Replace('\\', '/');

        string full;
        try { full = Path.GetFullPath(filePath); }
        catch { return filePath; }

        static string? TryRelativize(string rootDir, string candidateFull)
        {
            if (string.IsNullOrWhiteSpace(rootDir)) return null;
            string rootFull;
            try { rootFull = Path.GetFullPath(rootDir); }
            catch { return null; }
            string prefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
                ? rootFull
                : rootFull + Path.DirectorySeparatorChar;
            if (candidateFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && candidateFull.Length > prefix.Length)
                return Path.GetRelativePath(rootFull, candidateFull).Replace('\\', '/');
            return null;
        }

        string? libRel = TryRelativize(WorkspacePaths.LibraryDir(), full);
        if (!string.IsNullOrEmpty(libRel)) return libRel;

        if (!string.IsNullOrEmpty(projectDir))
        {
            string? projRel = TryRelativize(projectDir, full);
            if (!string.IsNullOrEmpty(projRel)) return projRel;
        }

        // Keep workspace-local assets (e.g., <PortableRoot>/samples/*.s2p) relative so moving a Portable folder never breaks links!
        string? wsRel = TryRelativize(WorkspacePaths.WorkspaceRootDir(), full);
        if (!string.IsNullOrEmpty(wsRel)) return wsRel;
        return filePath;
    }

    /// <summary>
    /// Resolves an S2P path relative to projectDir, LibraryDir, safe local absolute path, or embedded assets/ suffix.
    /// Blocks relative path traversal outside roots and blocks UNC/SMB network paths (S-2).
    /// </summary>
    public static string? ResolveStageS2pPath(string? s2pPath, string? projectDir = null, bool allowSiblingFallback = true)
    {
        if (string.IsNullOrWhiteSpace(s2pPath)) return null;

        string trimmed = s2pPath.Trim();
        string normAbs = trimmed.Replace('/', '\\');
        // Reject UNC/SMB network paths (\\, //, /\, \/) before any fallback (including sibling filename lookup).
        if (normAbs.StartsWith(@"\\", StringComparison.Ordinal)) return null;

        bool hasDrivePrefix = normAbs.Length >= 2 && char.IsAsciiLetter(normAbs[0]) && normAbs[1] == ':';
        bool isLocalDrivePath = hasDrivePrefix && normAbs.Length >= 3 && normAbs[2] == '\\';
        // Reject drive-relative paths (e.g. C:foo.s2p) and NTFS alternate data streams (foo.s2p:stream).
        if (hasDrivePrefix && !isLocalDrivePath) return null;
        if (normAbs.IndexOf(':', isLocalDrivePath ? 2 : 0) >= 0) return null;

        if (!string.IsNullOrEmpty(projectDir))
        {
            string? projRel = WorkspacePaths.ResolvePathUnderRoot(projectDir, trimmed);
            if (!string.IsNullOrEmpty(projRel) && File.Exists(projRel))
                return projRel;
        }

        string? libRel = WorkspacePaths.ResolveLibraryAssetPath(trimmed);
        if (!string.IsNullOrEmpty(libRel) && File.Exists(libRel))
            return libRel;

        string? wsRel = WorkspacePaths.ResolvePathUnderRoot(WorkspacePaths.WorkspaceRootDir(), trimmed);
        if (!string.IsNullOrEmpty(wsRel) && File.Exists(wsRel))
            return wsRel;

        // Only allow direct filesystem lookup for explicit local drive-letter paths
        // (blocks .. traversal via CWD AND standard/mixed-slash UNC paths).
        if (isLocalDrivePath && Path.IsPathFullyQualified(normAbs) && File.Exists(normAbs))
        {
            return normAbs;
        }

        // Recover library/sample assets only at genuine segment boundaries ("/assets/" or "/samples/"), never "my_assets/".
        string norm = trimmed.Replace('\\', '/');
        string? assetsSubPath = null;
        if (norm.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
            assetsSubPath = norm;
        else
        {
            int idx = norm.IndexOf("/assets/", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) assetsSubPath = norm[(idx + 1)..];
        }
        if (!string.IsNullOrEmpty(assetsSubPath))
        {
            string? recovered = WorkspacePaths.ResolveLibraryAssetPath(assetsSubPath);
            if (!string.IsNullOrEmpty(recovered) && File.Exists(recovered))
                return recovered;
        }
        string? samplesSubPath = null;
        if (norm.StartsWith("samples/", StringComparison.OrdinalIgnoreCase))
            samplesSubPath = norm;
        else
        {
            int sIdx = norm.IndexOf("/samples/", StringComparison.OrdinalIgnoreCase);
            if (sIdx >= 0) samplesSubPath = norm[(sIdx + 1)..];
        }
        if (!string.IsNullOrEmpty(samplesSubPath))
        {
            string? recoveredSample = WorkspacePaths.ResolvePathUnderRoot(WorkspacePaths.WorkspaceRootDir(), samplesSubPath);
            if (!string.IsNullOrEmpty(recoveredSample) && File.Exists(recoveredSample))
                return recoveredSample;
        }

        // Last-resort sibling lookup by filename next to the .rfp.json file (only when enabled),
        // routed through ResolvePathUnderRoot so hostile filenames can never escape projectDir.
        if (allowSiblingFallback && !string.IsNullOrEmpty(projectDir))
        {
            string fileName = Path.GetFileName(trimmed);
            if (!string.IsNullOrEmpty(fileName) && fileName != "." && fileName != "..")
            {
                string? sibling = WorkspacePaths.ResolvePathUnderRoot(projectDir, fileName);
                if (!string.IsNullOrEmpty(sibling) && File.Exists(sibling)) return sibling;
                string? sub = WorkspacePaths.ResolvePathUnderRoot(projectDir, Path.Combine("s2p", fileName));
                if (!string.IsNullOrEmpty(sub) && File.Exists(sub)) return sub;
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves all stage S2P files for a loaded project: prefers exact live disk files (project-relative, library-relative,
    /// or local absolute), falls back to stage-embedded Touchstone text before loose basename sibling guessing so embedded
    /// data is never hijacked by an unrelated sibling file, and returns explicit warnings for missing files.
    /// </summary>
    public static (Dictionary<string, Touchstone2Port> Map, int EmbeddedFallbackCount, List<string> MissingWarnings)
        ResolveProjectS2pMap(ChainProject project, string? projectDir = null)
    {
        var map = new Dictionary<string, Touchstone2Port>();
        int embeddedCount = 0;
        var warnings = new List<string>();

        for (int i = 0; i < project.Stages.Count; i++)
        {
            var st = project.Stages[i];
            if (st.Kind == StageKind.SwitchFilterBank) continue;
            bool hasPath = !string.IsNullOrWhiteSpace(st.S2pPath);
            bool hasEmbedded = !string.IsNullOrWhiteSpace(st.S2pEmbeddedText);
            if (!hasPath && !hasEmbedded) continue;

            string? diskError = null;
            if (hasPath)
            {
                // Exact path resolution first (no loose basename sibling guessing when embedded Touchstone data is present)
                string? resolved = ResolveStageS2pPath(st.S2pPath, projectDir, allowSiblingFallback: !hasEmbedded);
                if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved))
                {
                    try
                    {
                        map[st.Id] = LoadTouchstoneFile(resolved);
                        continue;
                    }
                    catch (Exception ex)
                    {
                        diskError = ex.Message;
                    }
                }
            }

            if (hasEmbedded)
            {
                try
                {
                    string fallbackName = hasPath ? Path.GetFileName(st.S2pPath!) : $"{st.PartNumber}.s2p";
                    map[st.Id] = Touchstone2Port.Parse(fallbackName, st.S2pEmbeddedText!);
                    embeddedCount++;
                    continue;
                }
                catch (Exception ex)
                {
                    diskError = diskError ?? ex.Message;
                }
            }

            string displayFile = hasPath ? Path.GetFileName(st.S2pPath!) : "(embedded)";
            string reason = string.IsNullOrEmpty(diskError)
                ? RFPlanner.Core.Localization.AppLanguage.Pick("文件不存在", "File not found")
                : RFPlanner.Core.Localization.AppLanguage.Pick($"解析失败: {diskError}", $"Parse failed: {diskError}");
            warnings.Add($"S{i + 1} {st.Name} ({displayFile}: {reason})");
        }

        return (map, embeddedCount, warnings);
    }

    public static void ExportCascadeCsv(string path, ChainProject project, EvaluationResult eval)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        var s = eval.Summary;
        string oip3Completeness = s.HasIncompleteOip3Data
            ? Pick("不完整(部分有源级缺失)", "Incomplete (missing active stages)")
            : Pick("完整", "Complete");
        string op1dbCompleteness = s.HasIncompleteOp1dbData
            ? Pick("不完整(部分有源级缺失)", "Incomplete (missing active stages)")
            : Pick("完整", "Complete");
        string dirStr = s.Direction == ChainDirection.Transmit ? "TX" : "RX";
        sb.AppendLine(Pick(
            FormattableString.Invariant($"方案名称,{CsvEsc(project.Config.Name)},方向,{dirStr},工作状态,{CsvEsc(s.ActiveStateName)},输入功率(dBm),{s.EffectivePinDbm:F2},中心频率(MHz),{s.EffectiveFreqMhz:0.######},终频(MHz),{s.FinalFreqMhz:0.######},带宽(MHz),{s.EffectiveBandwidthMhz:0.######},温度(K),{s.EffectiveTempK:F2}"),
            FormattableString.Invariant($"Project,{CsvEsc(project.Config.Name)},Direction,{dirStr},State,{CsvEsc(s.ActiveStateName)},Pin(dBm),{s.EffectivePinDbm:F2},CenterFreq(MHz),{s.EffectiveFreqMhz:0.######},FinalFreq(MHz),{s.FinalFreqMhz:0.######},BW(MHz),{s.EffectiveBandwidthMhz:0.######},Temp(K),{s.EffectiveTempK:F2}")));
        sb.AppendLine(Pick(
            FormattableString.Invariant($"总增益(dB),{s.TotalGainDb:F2},总NF(dB),{s.TotalNfDb:F2},总IIP3(dBm),{FmtOpt(s.TotalIip3Dbm)},总OIP3(dBm),{FmtOpt(s.TotalOip3Dbm)},总IIP2(dBm),{FmtOpt(s.TotalIip2Dbm)},总OP1dB(dBm),{FmtOpt(s.TotalOp1dbDbm)},输出功率(dBm),{s.OutputPowerDbm:F2},输出噪密(dBm/Hz),{s.OutputNoiseDensityDbmHz:F2},PAE(%),{FmtOpt(s.PaePct)},SFDR(dB),{FmtOpt(s.SfdrDb)},输出SNR(dB),{s.SnrOutDb:F2},OIP3数据,{oip3Completeness},OP1dB数据,{op1dbCompleteness}"),
            FormattableString.Invariant($"TotalGain(dB),{s.TotalGainDb:F2},TotalNF(dB),{s.TotalNfDb:F2},TotalIIP3(dBm),{FmtOpt(s.TotalIip3Dbm)},TotalOIP3(dBm),{FmtOpt(s.TotalOip3Dbm)},TotalIIP2(dBm),{FmtOpt(s.TotalIip2Dbm)},TotalOP1dB(dBm),{FmtOpt(s.TotalOp1dbDbm)},Pout(dBm),{s.OutputPowerDbm:F2},OutNoise(dBm/Hz),{s.OutputNoiseDensityDbmHz:F2},PAE(%),{FmtOpt(s.PaePct)},SFDR(dB),{FmtOpt(s.SfdrDb)},OutSNR(dB),{s.SnrOutDb:F2},OIP3Data,{oip3Completeness},OP1dBData,{op1dbCompleteness}")));
        sb.AppendLine();
        sb.AppendLine(Pick(
            "级序号,分组,器件名称,型号,类型,状态,单级增益(dB),单级NF(dB),单级OIP3(dBm),单级OIP2(dBm),单级OP1dB(dBm),输入频率(MHz),输出频率(MHz),Pin(dBm),Pout(dBm),P1dB裕量(dB),累计增益(dB),累计NF(dB),NF占比(%),IP3占比(%),累计IIP3(dBm),累计OIP3(dBm),累计IIP2(dBm),累计OP1dB(dBm),Vctrl(V)",
            "Stage,Group,Name,PartNumber,Kind,Status,Gain(dB),NF(dB),OIP3(dBm),OIP2(dBm),OP1dB(dBm),FreqIn(MHz),FreqOut(MHz),Pin(dBm),Pout(dBm),P1dBMargin(dB),CumGain(dB),CumNF(dB),NFShare(%),IP3Share(%),CumIIP3(dBm),CumOIP3(dBm),CumIIP2(dBm),CumOP1dB(dBm),Vctrl(V)"));

        foreach (var st in eval.Stages)
        {
            bool hasWarn = (st.Status != LevelStatus.Normal && !string.IsNullOrEmpty(st.StatusReason)) || !string.IsNullOrEmpty(st.ArchitectureWarning);
            string stStatus = st.Bypassed ? Pick("旁路", "Bypassed")
                : !string.IsNullOrEmpty(st.ArchitectureWarning) ? st.ArchitectureWarning!
                : (st.LimiterClamped && st.Status != LevelStatus.Overloaded) ? Pick("限幅钳位", "Limiter Clamped")
                : hasWarn ? st.StatusReason!
                : st.Status switch
                {
                    LevelStatus.Normal => Pick("正常", "Normal"),
                    LevelStatus.NearCompression => Pick("临近压缩", "Near Compression"),
                    LevelStatus.Overloaded => Pick("过载", "Overloaded"),
                    _ => Pick("正常", "Normal")
                };
            sb.AppendLine(string.Join(",",
                $"S{st.Index}",
                CsvEsc(st.Group),
                CsvEsc(st.Name),
                CsvEsc(st.PartNumber),
                st.Kind.ShortLabel(),
                CsvEsc(stStatus),
                st.StageGainDb.ToString("F2", CultureInfo.InvariantCulture),
                st.StageNfDb.ToString("F2", CultureInfo.InvariantCulture),
                FmtOpt(st.StageOip3Dbm),
                FmtOpt(st.StageOip2Dbm),
                FmtOpt(st.StageOp1dbDbm),
                st.FreqInMhz.ToString("0.######", CultureInfo.InvariantCulture),
                st.FreqOutMhz.ToString("0.######", CultureInfo.InvariantCulture),
                st.PinDbm.ToString("F2", CultureInfo.InvariantCulture),
                st.PoutDbm.ToString("F2", CultureInfo.InvariantCulture),
                FmtOpt(st.BackoffToP1db),
                st.CumGainDb.ToString("F2", CultureInfo.InvariantCulture),
                st.CumNfDb.ToString("F2", CultureInfo.InvariantCulture),
                st.NfContributionPct.ToString("F1", CultureInfo.InvariantCulture),
                st.Iip3ContributionPct.ToString("F1", CultureInfo.InvariantCulture),
                FmtOpt(st.CumIip3Dbm),
                FmtOpt(st.CumOip3Dbm),
                FmtOpt(st.CumIip2Dbm),
                FmtOpt(st.CumOp1dbDbm),
                FmtOpt(st.VvaControlVoltageV)));
        }

        // Atomic write UTF-8 with BOM so Excel renders Chinese headers flawlessly
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Sanitizes v1.3.x stage fields (DataProvenance, TempDrift, FreqParamTable, VvaCurve) so loaded projects
    /// and imported .rflib/JSON component library entries share identical safety &amp; finite-value guarantees.
    /// </summary>
    public static void SanitizeStageV130Fields(Stage st)
    {
        if (st == null) return;
        if (st.DataProvenance.HasValue && !Enum.IsDefined(st.DataProvenance.Value))
            st.DataProvenance = null;
        if (st.TempDrift != null)
        {
            st.TempDrift.RefTempC = double.IsFinite(st.TempDrift.RefTempC) ? Math.Clamp(st.TempDrift.RefTempC, -100.0, 150.0) : 25.0;
            st.TempDrift.GainDbPerC = double.IsFinite(st.TempDrift.GainDbPerC) ? Math.Clamp(st.TempDrift.GainDbPerC, -1.0, 1.0) : 0.0;
            st.TempDrift.NfDbPerC = double.IsFinite(st.TempDrift.NfDbPerC) ? Math.Clamp(st.TempDrift.NfDbPerC, -1.0, 1.0) : 0.0;
            st.TempDrift.Oip3DbPerC = double.IsFinite(st.TempDrift.Oip3DbPerC) ? Math.Clamp(st.TempDrift.Oip3DbPerC, -1.0, 1.0) : 0.0;
            st.TempDrift.Op1dbDbPerC = double.IsFinite(st.TempDrift.Op1dbDbPerC) ? Math.Clamp(st.TempDrift.Op1dbDbPerC, -1.0, 1.0) : 0.0;
        }
        if (st.FreqParamTable != null)
        {
            st.FreqParamTable.RemoveAll(p => p == null || !double.IsFinite(p.FreqMhz) || p.FreqMhz <= 0.0 || !double.IsFinite(p.GainDb) || !double.IsFinite(p.NfDb) || p.NfDb < 0.0);
            foreach (var p in st.FreqParamTable)
            {
                p.Oip3Dbm = p.Oip3Dbm is double o3 && double.IsFinite(o3) ? o3 : null;
                p.Op1dbDbm = p.Op1dbDbm is double op1 && double.IsFinite(op1) ? op1 : null;
            }
            st.FreqParamTable = st.FreqParamTable.OrderBy(p => p.FreqMhz).ToList();
        }
        if (st.Kind == StageKind.Attenuator && st.EffectiveAttenuatorType() == AttenuatorType.Vva && st.VvaCurve != null)
        {
            st.VvaCurve.Points ??= [];
            st.VvaCurve.Points.RemoveAll(pt => pt == null || !double.IsFinite(pt.VoltageV) || !double.IsFinite(pt.AttenDb));
            foreach (var pt in st.VvaCurve.Points)
            {
                pt.VoltageV = Math.Clamp(pt.VoltageV, -50.0, 50.0);
                pt.AttenDb = Math.Clamp(pt.AttenDb, 0.0, 120.0);
            }
            if (st.VvaCurve.Points.Count < 2)
                st.VvaCurve = VvaCurveSpec.DefaultPositive5V();
            if (!double.IsFinite(st.VvaCurve.ControlVoltageV))
                st.VvaCurve.ControlVoltageV = st.VvaCurve.SolveVoltageForAttenDb(Math.Max(-st.GainDb, 0.0));
        }
        else if (st.Kind != StageKind.Attenuator)
        {
            st.VvaCurve = null;
        }
    }

    private static string FmtOpt(double? v) =>
        v.HasValue ? v.Value.ToString("F2", CultureInfo.InvariantCulture) : "";

    private static string CsvEsc(string? raw)
    {
        string s = raw ?? "";
        // Guard Excel formula injection on non-numeric strings starting with =, +, -, @, tab, CR
        if (s.Length > 0 && (s[0] == '=' || s[0] == '@' || s[0] == '\t' || s[0] == '\r'
            || ((s[0] == '+' || s[0] == '-') && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
        {
            s = "'" + s;
        }
        return (s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r'))
            ? $"\"{s.Replace("\"", "\"\"")}\""
            : s;
    }
}
