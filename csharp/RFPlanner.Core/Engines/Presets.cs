using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

public static class Presets
{
    // The two dual-conversion examples use a 400 MHz IF and need a narrower passband.
    private static SystemConfig WithRfDefaults(SystemConfig config, double bandwidthMhz = 1000)
    {
        config.WorkFrequencyStartMhz ??= 2000;
        config.WorkFrequencyStopMhz ??= 18000;
        config.BandwidthMhz = bandwidthMhz;
        config.MinInputPowerDbm ??= -80;
        config.TypicalInputPowerDbm ??= -65;
        config.MaxInputPowerDbm ??= -50;
        config.ReferenceImpedanceOhm ??= 50;
        config.MinTemperatureC ??= -40;
        config.MaxTemperatureC ??= 70;
        return config;
    }

    public static ChainProject BlankChain(bool includeAmplifier = true) => new()
    {
        Config = WithRfDefaults(new SystemConfig
        {
            Name = Pick("新建射频链路", "New RF Chain"),
            InputPowerDbm = -50.0,
            CenterFreqMhz = 10000.0,
            Direction = ChainDirection.Receive,
            TemperatureK = CascadeEngine.DefaultAmbientTempK,
            RequiredSnrDb = 10.0,
            Iip3Method = Iip3Method.CoherentVoltage
        }),
        Stages = includeAmplifier ? [Stage.DefaultForKind(StageKind.Amplifier, "blank-1")] : [],
        States = new List<OperatingState> { OperatingState.Nominal("st-nom", Pick("常温标称", "Nominal (25°C)")) },
        ActiveState = 0
    };

    /// <summary>Built-in Preset 1: 2-18 GHz Broadband Superheterodyne Receiver (9-stage, 4 states).</summary>
    public static ChainProject Broadband2To18GHzRx()
    {
        var highGain = OperatingState.Nominal("st-hg", Pick("弱信号高增益", "Weak Signal / High Gain"));
        highGain.InputPowerDbm = -75.0;
        highGain.StageGainDeltas["s5"] = 4.0;

        var strongSig = OperatingState.Nominal("st-strong", Pick("强信号衰减态", "Strong Signal / Atten"));
        strongSig.InputPowerDbm = -15.0;
        strongSig.StageGainDeltas["s5"] = -16.0;

        var hotCorner = OperatingState.Nominal("st-hot", Pick("高温 +85°C", "Hot Corner (+85°C)"));
        hotCorner.TemperatureK = 358.15;
        hotCorner.StageGainDeltas["s3"] = -1.5;
        hotCorner.StageGainDeltas["s8"] = -1.0;
        hotCorner.StageNfDeltas["s3"] = 0.7;
        hotCorner.StageNfDeltas["s8"] = 0.6;

        return new ChainProject
        {
            Config = WithRfDefaults(new SystemConfig
            {
                Name = Pick("2-18 GHz 宽带超外差接收机", "2–18 GHz Wideband Superhet Receiver"),
                InputPowerDbm = -50.0,
                CenterFreqMhz = 10000.0,
                TemperatureK = CascadeEngine.DefaultAmbientTempK,
                RequiredSnrDb = 10.0,
                Iip3Method = Iip3Method.CoherentVoltage
            }),
            Stages = new List<Stage>
            {
                new() { Id = "s1", Group = Pick("射频前端", "RF Front-End"), Name = Pick("输入限幅器", "Input Limiter"), PartNumber = "VLM-183+", Vendor = "Mini-Circuits", Kind = StageKind.Limiter, GainDb = -0.8, NfDb = 0.8, Oip3Dbm = 38.0, Oip2Dbm = 68.0, Op1dbDbm = 15.0, MaxPinDbm = 30.0, VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5, UnitCost = 180 },
                new() { Id = "s2", Group = Pick("射频前端", "RF Front-End"), Name = Pick("预选开关滤波组", "Preselector SFB"), PartNumber = "SFB-4CH-18G", Vendor = "Custom", Kind = StageKind.SwitchFilterBank, GainDb = -4.5, NfDb = 4.5, Oip3Dbm = 45.0, Oip2Dbm = 70.0, Op1dbDbm = 25.0, MaxPinDbm = 31.0, VswrIn = 1.6, VswrOut = 1.6, GainTolDb = 0.6, NfTolDb = 0.4, Oip3TolDb = 1.5, DcVoltageV = 5.0, DcCurrentMa = 20.0, UnitCost = 650, FilterBank = FilterBankSpec.DefaultBroadband4Band() },
                new() { Id = "s3", Group = Pick("射频前端", "RF Front-End"), Name = Pick("宽带低噪放", "Wideband LNA"), PartNumber = "HMC902LP3E", Vendor = "ADI", Kind = StageKind.Amplifier, GainDb = 19.0, NfDb = 1.9, Oip3Dbm = 28.0, Oip2Dbm = 46.0, Op1dbDbm = 16.0, MaxPinDbm = 10.0, VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5, DcVoltageV = 3.5, DcCurrentMa = 80.0, UnitCost = 420 },
                new() { Id = "s4", Group = Pick("射频前端", "RF Front-End"), Name = Pick("宽带均衡器", "Wideband Equalizer"), PartNumber = "EQY-4-24+", Vendor = "Mini-Circuits", Kind = StageKind.Equalizer, GainDb = -2.5, NfDb = 2.5, EqualizerSlopeDb = 4.0, MaxPinDbm = 27.0, VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5, UnitCost = 95 },
                new() { Id = "s5", Group = Pick("增益控制", "Gain Control"), Name = Pick("数控衰减器", "Digital Step Attenuator"), PartNumber = "HMC1119", Vendor = "ADI", Kind = StageKind.Attenuator, GainDb = -4.0, NfDb = 4.0, Oip3Dbm = 45.0, Oip2Dbm = 72.0, Op1dbDbm = 24.0, MaxPinDbm = 30.0, VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5, DcVoltageV = 3.3, DcCurrentMa = 5.0, UnitCost = 210 },
                new()
                {
                    Id = "s6", Group = Pick("下变频段", "Down-Conversion"), Name = Pick("宽带混频器", "Wideband Mixer"), PartNumber = "MM1-0220HSM", Vendor = "Marki", Kind = StageKind.Mixer,
                    GainDb = -8.5, NfDb = 9.0, Oip3Dbm = 15.5, Oip2Dbm = 40.0, Op1dbDbm = 6.5, MaxPinDbm = 20.0,
                    VswrIn = 1.8, VswrOut = 1.8, GainTolDb = 0.8, NfTolDb = 0.6, Oip3TolDb = 2.0, UnitCost = 580,
                    Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, TargetIfMhz = 1200.0 }
                },
                new() { Id = "s7", Group = Pick("中频通道", "IF Channel"), Name = Pick("中频带通滤波", "IF Bandpass Filter"), PartNumber = "IF-BPF-1200M", Vendor = "Custom", Kind = StageKind.Filter, GainDb = -2.0, NfDb = 2.0, MaxPinDbm = 27.0, VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5, FilterPassbandStartMhz = 950.0, FilterPassbandStopMhz = 1450.0, FilterRejectionDb = 55.0, UnitCost = 160 },
                new() { Id = "s8", Group = Pick("中频通道", "IF Channel"), Name = Pick("中频驱动放大", "IF Driver Amp"), PartNumber = "ADL5536", Vendor = "ADI", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 2.6, Oip3Dbm = 42.0, Oip2Dbm = 60.0, Op1dbDbm = 20.0, MaxPinDbm = 15.0, VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5, DcVoltageV = 5.0, DcCurrentMa = 105.0, UnitCost = 145 }
            },
            States = new List<OperatingState>
            {
                OperatingState.Nominal("st-nom", Pick("标称态", "Nominal")),
                highGain,
                strongSig,
                hotCorner
            },
            ActiveState = 0
        };
    }

    /// <summary>Built-in Preset 2: 2-18 GHz RF Front-End &amp; Switch Matrix (7-stage, non-converting).</summary>
    public static ChainProject RfFrontendMatrix()
    {
        var highGain = OperatingState.Nominal("mst-hg", Pick("高增益 (DSA 0dB)", "High Gain (DSA 0 dB)"));
        highGain.StageGainDeltas["m4"] = 6.0;

        var lnaBypass = OperatingState.Nominal("mst-byp", Pick("LNA 旁路直通", "LNA Bypass"));
        lnaBypass.InputPowerDbm = -10.0;
        lnaBypass.StageBypassOverrides["m2"] = true;

        return new ChainProject
        {
            Config = WithRfDefaults(new SystemConfig
            {
                Name = Pick("2-18 GHz 射频前端 / 开关矩阵", "2–18 GHz RF Front-End & Switch Matrix"),
                InputPowerDbm = -35.0,
                CenterFreqMhz = 10000.0,
                TemperatureK = CascadeEngine.DefaultAmbientTempK,
                RequiredSnrDb = 10.0,
                Iip3Method = Iip3Method.CoherentVoltage
            }),
            Stages = new List<Stage>
            {
                new() { Id = "m1", Group = Pick("输入切换", "Input Switch"), Name = Pick("输入 SPDT 开关", "Input SPDT Switch"), PartNumber = "ADRF5020", Kind = StageKind.Switch, GainDb = -1.6, NfDb = 1.6, Oip3Dbm = 50.0, Oip2Dbm = 74.0, Op1dbDbm = 27.0, MaxPinDbm = 30.0, VswrIn = 1.45, VswrOut = 1.45 },
                new() { Id = "m2", Group = Pick("前置放大", "Pre-Amp"), Name = Pick("低噪放 LNA", "Low-Noise Amp"), PartNumber = "TGA2525", Vendor = "Qorvo", Kind = StageKind.Amplifier, GainDb = 21.0, NfDb = 1.8, Oip3Dbm = 29.0, Oip2Dbm = 48.0, Op1dbDbm = 17.0, MaxPinDbm = 12.0, VswrIn = 1.45, VswrOut = 1.45 },
                new() { Id = "m3", Group = Pick("幅频校正", "Gain Equalization"), Name = Pick("斜率均衡器", "Slope Equalizer"), PartNumber = "AEQ-2-18", Kind = StageKind.Equalizer, GainDb = -3.0, NfDb = 3.0, MaxPinDbm = 27.0, VswrIn = 1.45, VswrOut = 1.45 },
                new() { Id = "m4", Group = Pick("幅频校正", "Gain Equalization"), Name = Pick("6位步进衰减", "6-Bit Step Attenuator"), PartNumber = "HMC1119", Kind = StageKind.Attenuator, GainDb = -6.0, NfDb = 6.0, Oip3Dbm = 45.0, Oip2Dbm = 72.0, Op1dbDbm = 24.0, MaxPinDbm = 31.0, VswrIn = 1.45, VswrOut = 1.45 },
                new() { Id = "m5", Group = Pick("开关矩阵", "Switch Matrix"), Name = Pick("1分4 功分网络", "4-Way Power Splitter"), PartNumber = "EP4KA+", Kind = StageKind.Splitter, GainDb = -7.2, NfDb = 7.2, MaxPinDbm = 30.0, VswrIn = 1.45, VswrOut = 1.45 },
                new() { Id = "m6", Group = Pick("开关矩阵", "Switch Matrix"), Name = Pick("矩阵选通开关", "Matrix Selector Switch"), PartNumber = "ADRF5044", Kind = StageKind.Switch, GainDb = -2.4, NfDb = 2.4, Oip3Dbm = 48.0, Oip2Dbm = 74.0, Op1dbDbm = 26.0, MaxPinDbm = 30.0, VswrIn = 1.45, VswrOut = 1.45 },
                new() { Id = "m7", Group = Pick("输出驱动", "Output Driver"), Name = Pick("宽带驱动放大", "Wideband Driver Amp"), PartNumber = "HMC462", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.8, Oip3Dbm = 32.0, Oip2Dbm = 50.0, Op1dbDbm = 19.0, MaxPinDbm = 15.0, VswrIn = 1.45, VswrOut = 1.45 }
            },
            States = new List<OperatingState>
            {
                OperatingState.Nominal("mst-nom", Pick("标称通路", "Nominal Path")),
                highGain,
                lnaBypass
            },
            ActiveState = 0
        };
    }

    /// <summary>Built-in Preset 3: 2-18 GHz Dual-Conversion Receiver (20-stage real-world template).</summary>
    public static ChainProject DualConversion20StageRx()
    {
        var highGain = OperatingState.Nominal("d20-hg", Pick("弱信号高增益", "Weak Signal / High Gain"));
        highGain.InputPowerDbm = -85.0;
        highGain.StageGainDeltas["d10"] = 4.0;
        highGain.StageGainDeltas["d15"] = 6.0;

        var strongSig = OperatingState.Nominal("d20-strong", Pick("强信号双DSA衰减", "Strong Signal / Dual DSA"));
        strongSig.InputPowerDbm = -15.0;
        strongSig.StageGainDeltas["d10"] = -18.0;
        strongSig.StageGainDeltas["d15"] = -16.0;

        var hotCorner = OperatingState.Nominal("d20-hot", Pick("高温 +85°C", "Hot Corner (+85°C)"));
        hotCorner.TemperatureK = 358.15;
        hotCorner.StageGainDeltas["d7"] = -1.5;
        hotCorner.StageGainDeltas["d11"] = -1.2;
        hotCorner.StageGainDeltas["d14"] = -1.0;
        hotCorner.StageGainDeltas["d18"] = -1.0;
        hotCorner.StageNfDeltas["d7"] = 0.7;
        hotCorner.StageNfDeltas["d11"] = 0.6;
        hotCorner.StageNfDeltas["d14"] = 0.5;
        hotCorner.StageNfDeltas["d18"] = 0.5;

        static Stage Mk(string id, string grp, string name, string pn, StageKind kind,
            double g, double nf, double? oip3, double? oip2, double? op1, double vswr) => new()
        {
            Id = id, Group = grp, Name = name, PartNumber = pn, Kind = kind,
            GainDb = g, NfDb = nf, Oip3Dbm = oip3, Oip2Dbm = oip2, Op1dbDbm = op1,
            MaxPinDbm = op1.HasValue ? Math.Max(25.0, Math.Ceiling(op1.Value - g + 1.0)) : 25.0, VswrIn = vswr, VswrOut = vswr,
            GainTolDb = 0.45, NfTolDb = 0.25, Oip3TolDb = 1.5
        };

        var mix1 = Mk("d12", Pick("一次变频", "1st Conv"), Pick("一级宽带混频", "1st Wideband Mixer"), "MM1-0220HSM", StageKind.Mixer, -8.5, 9.0, 15.5, 40.0, 6.5, 1.8);
        mix1.Mixer = new MixerSpec { LoFreqMhz = 13600.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, TargetIfMhz = 3600.0 };

        var mix2 = Mk("d16", Pick("二次变频", "2nd Conv"), Pick("二级中频混频", "2nd IF Mixer"), "ADE-25MH+", StageKind.Mixer, -6.8, 7.0, 18.0, 48.0, 9.0, 1.6);
        mix2.Mixer = new MixerSpec { LoFreqMhz = 4000.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, TargetIfMhz = 400.0 };

        var bpfRf = Mk("d5", Pick("射频前端", "RF Front-End"), Pick("预选带通滤波", "Preselector BPF"), "BPF-6-12G", StageKind.Filter, -2.2, 2.2, null, null, null, 1.6);
        bpfRf.FilterType = FilterType.BandPass;
        bpfRf.FilterPassbandStartMhz = 6000.0;
        bpfRf.FilterPassbandStopMhz = 12000.0;
        bpfRf.FilterRejectionDb = 50.0;

        var bpfIf1 = Mk("d13", Pick("一中频通道", "1st IF"), Pick("一中频带通", "1st IF BPF"), "BPF-3600M", StageKind.Filter, -2.4, 2.4, null, null, null, 1.55);
        bpfIf1.FilterType = FilterType.BandPass;
        bpfIf1.FilterPassbandStartMhz = 3350.0;
        bpfIf1.FilterPassbandStopMhz = 3850.0;
        bpfIf1.FilterRejectionDb = 55.0;

        var sawIf2 = Mk("d17", Pick("二中频通道", "2nd IF"), Pick("二中频声表", "2nd IF SAW"), "SAW-400M", StageKind.Filter, -3.5, 3.5, null, null, null, 1.5);
        sawIf2.FilterType = FilterType.BandPass;
        sawIf2.FilterPassbandStartMhz = 300.0;
        sawIf2.FilterPassbandStopMhz = 500.0;
        sawIf2.FilterRejectionDb = 60.0;

        var cpl20 = Mk("d3", Pick("射频前端", "RF Front-End"), Pick("自检注入耦合", "BIT Injection Coupler"), "CPL-20dB", StageKind.Coupler, -0.7, 0.7, null, null, null, 1.3);
        cpl20.CouplerCouplingDb = 20.0;

        var lpf = Mk("d19", Pick("二中频通道", "2nd IF"), Pick("抗混叠低通", "Anti-Alias LPF"), "LPF-600M", StageKind.Filter, -1.2, 1.2, null, null, null, 1.3);
        lpf.FilterType = FilterType.LowPass;
        lpf.FilterPassbandStopMhz = 600.0;
        lpf.FilterRejectionDb = 50.0;

        return new ChainProject
        {
            Config = WithRfDefaults(new SystemConfig
            {
                Name = Pick("2-18 GHz 双变频宽带接收机 (19级)", "2–18 GHz Dual-Conversion Wideband Receiver (19 Stages)"),
                InputPowerDbm = -55.0,
                CenterFreqMhz = 10000.0,
                TemperatureK = CascadeEngine.DefaultAmbientTempK,
                RequiredSnrDb = 10.0,
                Iip3Method = Iip3Method.CoherentVoltage
            }, bandwidthMhz: 200),
            Stages = new List<Stage>
            {
                Mk("d1", Pick("射频前端", "RF Front-End"), Pick("输入射频电缆", "Input RF Cable"), "SUCOFLEX-104", StageKind.Cable, -0.8, 0.8, null, null, null, 1.25),
                Mk("d2", Pick("射频前端", "RF Front-End"), Pick("PIN 限幅器", "PIN Limiter"), "VLM-183+", StageKind.Limiter, -0.8, 0.8, 38.0, 65.0, 15.0, 1.45),
                cpl20,
                Mk("d4", Pick("射频前端", "RF Front-End"), Pick("预选输入开关", "Preselector In SW"), "ADRF5020", StageKind.Switch, -1.6, 1.6, 50.0, 74.0, 27.0, 1.4),
                bpfRf,
                Mk("d6", Pick("射频前端", "RF Front-End"), Pick("预选输出开关", "Preselector Out SW"), "ADRF5020", StageKind.Switch, -1.6, 1.6, 50.0, 74.0, 27.0, 1.4),
                Mk("d7", Pick("低噪放大", "LNA"), Pick("一级低噪放", "1st-Stage LNA"), "TGA2525", StageKind.Amplifier, 20.0, 1.8, 29.0, 48.0, 17.0, 1.55),
                Mk("d8", Pick("低噪放大", "LNA"), Pick("级间匹配衰减", "Interstage Pad"), "GAT-2+", StageKind.Attenuator, -2.0, 2.0, null, null, null, 1.15),
                Mk("d9", Pick("低噪放大", "LNA"), Pick("宽带斜率均衡", "Slope Equalizer"), "EQY-4-24+", StageKind.Equalizer, -2.5, 2.5, null, null, null, 1.4),
                Mk("d10", Pick("低噪放大", "LNA"), Pick("射频数控衰减", "RF Step Atten"), "HMC1119", StageKind.Attenuator, -4.0, 4.0, 45.0, 72.0, 24.0, 1.45),
                Mk("d11", Pick("一次变频", "1st Conv"), Pick("一变频驱动", "1st Mixer Driver"), "HMC462", StageKind.Amplifier, 14.0, 2.8, 32.0, 50.0, 19.0, 1.5),
                mix1,
                bpfIf1,
                Mk("d14", Pick("一中频通道", "1st IF"), Pick("一中频放大", "1st IF Amp"), "ADL5536", StageKind.Amplifier, 18.0, 2.6, 42.0, 62.0, 20.0, 1.3),
                Mk("d15", Pick("一中频通道", "1st IF"), Pick("中频数控衰减", "IF Step Atten"), "PE43711", StageKind.Attenuator, -6.0, 6.0, 50.0, 78.0, 26.0, 1.3),
                mix2,
                sawIf2,
                Mk("d18", Pick("二中频通道", "2nd IF"), Pick("二中频驱动", "2nd IF Driver"), "ADL5536", StageKind.Amplifier, 19.0, 2.6, 42.0, 62.0, 20.0, 1.25),
                lpf
            },
            States = new List<OperatingState>
            {
                OperatingState.Nominal("d20-nom", Pick("标称态", "Nominal")),
                highGain,
                strongSig,
                hotCorner
            },
            ActiveState = 0
        };
    }

    /// <summary>Built-in Preset 4: 2-18 GHz Broadband Up-Converting Transmit Chain (TX Mode).</summary>
    public static ChainProject Broadband2To18GHzTx()
    {
        var backoff = OperatingState.Nominal("tx-bo", Pick("线性回退 (-6dB)", "Linear Backoff (-6 dB)"));
        backoff.InputPowerDbm = -16.0;
        backoff.StageGainDeltas["tx3"] = -6.0;

        var fullPwr = OperatingState.Nominal("tx-max", Pick("满功率发射态", "Full Power TX"));
        fullPwr.InputPowerDbm = -6.0;
        fullPwr.StageGainDeltas["tx3"] = 3.0;

        return new ChainProject
        {
            Config = WithRfDefaults(new SystemConfig
            {
                Name = Pick("2-18 GHz 宽带发射链路 (TX)", "2–18 GHz Wideband Transmit Chain (TX)"),
                Direction = ChainDirection.Transmit,
                InputPowerDbm = -10.0,
                MinInputPowerDbm = -25.0,
                TypicalInputPowerDbm = -10.0,
                MaxInputPowerDbm = -4.0,
                CenterFreqMhz = 1200.0,
                TemperatureK = CascadeEngine.DefaultAmbientTempK,
                RequiredSnrDb = 15.0,
                Iip3Method = Iip3Method.CoherentVoltage,
                TargetMinGainDb = 35.0,
                TargetMaxNfDb = null,
                TargetMinOp1dbDbm = 30.0,
                TargetMinIip3Dbm = null,
                TargetMaxDcPowerW = 15.0
            }),
            Stages = new List<Stage>
            {
                new() { Id = "tx1", Group = Pick("中频激励", "IF Drive"), Name = Pick("中频低通滤波", "IF Lowpass Filter"), PartNumber = "LPF-1600M", Vendor = "Mini-Circuits", Kind = StageKind.Filter, FilterType = FilterType.LowPass, GainDb = -1.5, NfDb = 1.5, MaxPinDbm = 27.0, VswrIn = 1.35, VswrOut = 1.35, FilterPassbandStopMhz = 1600.0, FilterRejectionDb = 50.0, UnitCost = 110 },
                new() { Id = "tx2", Group = Pick("中频激励", "IF Drive"), Name = Pick("中频驱动放大", "IF Driver Amp"), PartNumber = "ADL5536", Vendor = "ADI", Kind = StageKind.Amplifier, GainDb = 18.0, NfDb = 2.6, Oip3Dbm = 42.0, Oip2Dbm = 60.0, Op1dbDbm = 20.0, MaxPinDbm = 15.0, VswrIn = 1.4, VswrOut = 1.4, DcVoltageV = 5.0, DcCurrentMa = 105.0, UnitCost = 145 },
                new() { Id = "tx3", Group = Pick("功率控制", "Power Control"), Name = Pick("发射数控衰减", "TX Digital Attenuator"), PartNumber = "HMC1119", Vendor = "ADI", Kind = StageKind.Attenuator, AttenuatorType = AttenuatorType.Dsa, AttenStepDb = 0.5, GainDb = -6.0, NfDb = 6.0, Oip3Dbm = 45.0, Op1dbDbm = 24.0, MaxPinDbm = 31.0, VswrIn = 1.45, VswrOut = 1.45, DcVoltageV = 3.3, DcCurrentMa = 5.0, UnitCost = 210 },
                new()
                {
                    Id = "tx4", Group = Pick("上变频段", "Up-Conversion"), Name = Pick("宽带上变频器", "Wideband Upconverter"), PartNumber = "MM1-0220HSM", Vendor = "Marki", Kind = StageKind.Mixer,
                    GainDb = -8.5, NfDb = 9.0, Oip3Dbm = 16.0, Oip2Dbm = 42.0, Op1dbDbm = 7.0, MaxPinDbm = 20.0,
                    VswrIn = 1.8, VswrOut = 1.8, UnitCost = 580,
                    Mixer = new MixerSpec { LoFreqMhz = 8800.0, Mode = MixerMode.UpConvert, NfMode = MixerNfMode.Ssb, AutoTrackLo = false, TargetIfMhz = 10000.0 }
                },
                new() { Id = "tx5", Group = Pick("射频滤波", "RF Filtering"), Name = Pick("发射开关滤波组", "TX Switch Filter Bank"), PartNumber = "SFB-4CH-18G", Vendor = "Custom", Kind = StageKind.SwitchFilterBank, GainDb = -4.5, NfDb = 4.5, Oip3Dbm = 45.0, Op1dbDbm = 28.0, MaxPinDbm = 34.0, VswrIn = 1.6, VswrOut = 1.6, DcVoltageV = 5.0, DcCurrentMa = 20.0, UnitCost = 650, FilterBank = FilterBankSpec.DefaultBroadband4Band() },
                new() { Id = "tx6", Group = Pick("末级功放", "Power Amp"), Name = Pick("宽带驱动放大", "Wideband Driver Amp"), PartNumber = "HMC462", Vendor = "ADI", Kind = StageKind.Amplifier, GainDb = 16.0, NfDb = 3.0, Oip3Dbm = 32.0, Op1dbDbm = 20.0, MaxPinDbm = 15.0, VswrIn = 1.5, VswrOut = 1.5, DcVoltageV = 5.0, DcCurrentMa = 140.0, UnitCost = 360 },
                new() { Id = "tx7", Group = Pick("末级功放", "Power Amp"), Name = Pick("GaN 宽带功放", "Wideband GaN PA"), PartNumber = "QPA2966", Vendor = "Qorvo", Kind = StageKind.Amplifier, GainDb = 24.0, NfDb = 5.5, Oip3Dbm = 42.0, Op1dbDbm = 34.0, MaxPinDbm = 20.0, VswrIn = 1.6, VswrOut = 1.6, DcVoltageV = 28.0, DcCurrentMa = 320.0, UnitCost = 1850 },
                new() { Id = "tx8", Group = Pick("输出检测", "Output Detect"), Name = Pick("定向检波耦合器", "Directional Coupler"), PartNumber = "CPL-20dB", Vendor = "Custom", Kind = StageKind.Coupler, GainDb = -0.8, NfDb = 0.8, CouplerCouplingDb = 20.0, MaxPinDbm = 43.0, VswrIn = 1.3, VswrOut = 1.3, UnitCost = 220 }
            },
            States = new List<OperatingState>
            {
                OperatingState.Nominal("tx-nom", Pick("标称发射态", "Nominal TX")),
                backoff,
                fullPwr
            },
            ActiveState = 0
        };
    }

    /// <summary>Built-in Template 2: 2-Stage Dual-Upconversion Broadband Transmitter (400 MHz -> 3.6 GHz -> 10 GHz, TX · 12 stages).</summary>
    public static ChainProject DualConversionTx()
    {
        var backoff = OperatingState.Nominal("dtx-bo", Pick("线性回退 (-6dB)", "Linear Backoff (-6 dB)"));
        backoff.InputPowerDbm = -20.0;
        backoff.StageGainDeltas["dtx5"] = -6.0;

        var fullPwr = OperatingState.Nominal("dtx-max", Pick("满功率发射态", "Full Power TX"));
        fullPwr.InputPowerDbm = -10.0;
        fullPwr.StageGainDeltas["dtx5"] = 4.0;

        var mix1 = new Stage
        {
            Id = "dtx3", Group = Pick("一次上变频", "1st Up-Conv"), Name = Pick("一级中频上混频", "1st IF Up-Mixer"), PartNumber = "ADE-25MH+", Vendor = "Mini-Circuits",
            Kind = StageKind.Mixer, GainDb = -6.8, NfDb = 7.0, Oip3Dbm = 18.0, Oip2Dbm = 48.0, Op1dbDbm = 9.0,
            MaxPinDbm = 20.0, VswrIn = 1.6, VswrOut = 1.6, GainTolDb = 0.5, NfTolDb = 0.4, Oip3TolDb = 1.5, UnitCost = 220,
            Mixer = new MixerSpec { LoFreqMhz = 3200.0, Mode = MixerMode.UpConvert, NfMode = MixerNfMode.Ssb, AutoTrackLo = false, TargetIfMhz = 3600.0 }
        };
        var mix2 = new Stage
        {
            Id = "dtx7", Group = Pick("二次上变频", "2nd Up-Conv"), Name = Pick("二级宽带上混频", "2nd RF Up-Mixer"), PartNumber = "MM1-0220HSM", Vendor = "Marki",
            Kind = StageKind.Mixer, GainDb = -8.5, NfDb = 9.0, Oip3Dbm = 16.0, Oip2Dbm = 42.0, Op1dbDbm = 7.0,
            MaxPinDbm = 20.0, VswrIn = 1.8, VswrOut = 1.8, GainTolDb = 0.7, NfTolDb = 0.5, Oip3TolDb = 2.0, UnitCost = 580,
            Mixer = new MixerSpec { LoFreqMhz = 6400.0, Mode = MixerMode.UpConvert, NfMode = MixerNfMode.Ssb, AutoTrackLo = false, TargetIfMhz = 10000.0 }
        };

        return new ChainProject
        {
            Config = WithRfDefaults(new SystemConfig
            {
                Name = Pick("2-18 GHz 二次上变频宽带发射机 (12级)", "2–18 GHz Dual-Upconversion Wideband Transmitter (12 Stages)"),
                Direction = ChainDirection.Transmit,
                InputPowerDbm = -14.0,
                MinInputPowerDbm = -25.0,
                TypicalInputPowerDbm = -14.0,
                MaxInputPowerDbm = -4.0,
                CenterFreqMhz = 400.0,
                TemperatureK = CascadeEngine.DefaultAmbientTempK,
                RequiredSnrDb = 15.0,
                Iip3Method = Iip3Method.CoherentVoltage,
                TargetMinGainDb = 36.0,
                TargetMaxNfDb = null,
                TargetMinOp1dbDbm = 30.0,
                TargetMinIip3Dbm = null,
                TargetMaxDcPowerW = 16.0,
                TargetMaxSpurDbc = -65.0
            }, bandwidthMhz: 200),
            Stages = new List<Stage>
            {
                new() { Id = "dtx1", Group = Pick("二中频激励", "2nd IF Drive"), Name = Pick("基带抗混叠低通", "Anti-Alias LPF"), PartNumber = "LPF-600M", Vendor = "Mini-Circuits", Kind = StageKind.Filter, FilterType = FilterType.LowPass, GainDb = -1.2, NfDb = 1.2, MaxPinDbm = 27.0, VswrIn = 1.3, VswrOut = 1.3, FilterPassbandStopMhz = 600.0, FilterRejectionDb = 50.0, UnitCost = 100 },
                new() { Id = "dtx2", Group = Pick("二中频激励", "2nd IF Drive"), Name = Pick("二中频驱动放大", "2nd IF Driver"), PartNumber = "ADL5536", Vendor = "ADI", Kind = StageKind.Amplifier, GainDb = 16.0, NfDb = 2.6, Oip3Dbm = 42.0, Oip2Dbm = 60.0, Op1dbDbm = 20.0, MaxPinDbm = 15.0, VswrIn = 1.35, VswrOut = 1.35, DcVoltageV = 5.0, DcCurrentMa = 105.0, UnitCost = 145 },
                mix1,
                new() { Id = "dtx4", Group = Pick("一中频通道", "1st IF"), Name = Pick("一中频带通滤波", "1st IF BPF"), PartNumber = "BPF-3600M", Vendor = "Custom", Kind = StageKind.Filter, FilterType = FilterType.BandPass, GainDb = -2.4, NfDb = 2.4, MaxPinDbm = 27.0, VswrIn = 1.5, VswrOut = 1.5, FilterPassbandStartMhz = 3350.0, FilterPassbandStopMhz = 3850.0, FilterRejectionDb = 55.0, UnitCost = 180 },
                new() { Id = "dtx5", Group = Pick("一中频通道", "1st IF"), Name = Pick("中频数控衰减", "IF Step Atten"), PartNumber = "PE43711", Vendor = "pSemi", Kind = StageKind.Attenuator, AttenuatorType = AttenuatorType.Dsa, AttenStepDb = 0.5, GainDb = -6.0, NfDb = 6.0, Oip3Dbm = 50.0, Op1dbDbm = 26.0, MaxPinDbm = 33.0, VswrIn = 1.35, VswrOut = 1.35, DcVoltageV = 3.3, DcCurrentMa = 5.0, UnitCost = 165 },
                new() { Id = "dtx6", Group = Pick("一中频通道", "1st IF"), Name = Pick("一中频激励放大", "1st IF Driver"), PartNumber = "HMC462", Vendor = "ADI", Kind = StageKind.Amplifier, GainDb = 14.0, NfDb = 2.8, Oip3Dbm = 32.0, Op1dbDbm = 19.0, MaxPinDbm = 15.0, VswrIn = 1.45, VswrOut = 1.45, DcVoltageV = 5.0, DcCurrentMa = 120.0, UnitCost = 320 },
                mix2,
                new() { Id = "dtx8", Group = Pick("射频滤波", "RF Filtering"), Name = Pick("射频预选滤波组", "RF Filter Bank"), PartNumber = "SFB-4CH-18G", Vendor = "Custom", Kind = StageKind.SwitchFilterBank, GainDb = -4.5, NfDb = 4.5, Oip3Dbm = 45.0, Op1dbDbm = 28.0, MaxPinDbm = 34.0, VswrIn = 1.6, VswrOut = 1.6, DcVoltageV = 5.0, DcCurrentMa = 20.0, UnitCost = 650, FilterBank = FilterBankSpec.DefaultBroadband4Band() },
                new() { Id = "dtx9", Group = Pick("末级功放", "Power Amp"), Name = Pick("射频驱动放大", "RF Driver Amp"), PartNumber = "HMC462", Vendor = "ADI", Kind = StageKind.Amplifier, GainDb = 16.0, NfDb = 3.0, Oip3Dbm = 32.0, Op1dbDbm = 20.0, MaxPinDbm = 15.0, VswrIn = 1.5, VswrOut = 1.5, DcVoltageV = 5.0, DcCurrentMa = 140.0, UnitCost = 360 },
                new() { Id = "dtx10", Group = Pick("末级功放", "Power Amp"), Name = Pick("GaN 宽带功放", "GaN Wideband PA"), PartNumber = "QPA2966", Vendor = "Qorvo", Kind = StageKind.Amplifier, GainDb = 24.0, NfDb = 5.5, Oip3Dbm = 42.0, Op1dbDbm = 34.0, MaxPinDbm = 20.0, VswrIn = 1.6, VswrOut = 1.6, DcVoltageV = 28.0, DcCurrentMa = 320.0, UnitCost = 1850 },
                new() { Id = "dtx11", Group = Pick("输出检测", "Output Sense"), Name = Pick("定向检波耦合器", "Output Coupler"), PartNumber = "CPL-20dB", Vendor = "Custom", Kind = StageKind.Coupler, GainDb = -0.8, NfDb = 0.8, CouplerCouplingDb = 20.0, MaxPinDbm = 43.0, VswrIn = 1.3, VswrOut = 1.3, UnitCost = 220 },
                new() { Id = "dtx12", Group = Pick("输出检测", "Output Sense"), Name = Pick("输出稳相电缆", "Output RF Cable"), PartNumber = "SUCOFLEX-104", Vendor = "Huber+Suhner", Kind = StageKind.Cable, GainDb = -0.9, NfDb = 0.9, MaxPinDbm = 43.0, VswrIn = 1.25, VswrOut = 1.25, UnitCost = 260 }
            },
            States = new List<OperatingState>
            {
                OperatingState.Nominal("dtx-nom", Pick("标称发射态", "Nominal TX")),
                backoff,
                fullPwr
            },
            ActiveState = 0
        };
    }

    /// <summary>Built-in Template 3: Limiter + Ultra-Low-Noise LNA Front-End Module (RX · 6 stages).</summary>
    public static ChainProject LimiterLnaFrontEnd()
    {
        var strongSig = OperatingState.Nominal("fe-strong", Pick("强信号保护态", "Strong Signal / Limiting"));
        strongSig.InputPowerDbm = 10.0;

        var hotCorner = OperatingState.Nominal("fe-hot", Pick("高温 +85°C", "Hot Corner (+85°C)"));
        hotCorner.TemperatureK = 358.15;
        hotCorner.StageGainDeltas["fe4"] = -1.2;
        hotCorner.StageNfDeltas["fe4"] = 0.6;
        hotCorner.StageGainDeltas["fe6"] = -1.0;
        hotCorner.StageNfDeltas["fe6"] = 0.5;

        return new ChainProject
        {
            Config = WithRfDefaults(new SystemConfig
            {
                Name = Pick("限幅低噪放接收前端 (6级)", "Limiter + LNA Receiver Front-End (6 Stages)"),
                Direction = ChainDirection.Receive,
                InputPowerDbm = -55.0,
                CenterFreqMhz = 10000.0,
                TemperatureK = CascadeEngine.DefaultAmbientTempK,
                RequiredSnrDb = 10.0,
                Iip3Method = Iip3Method.CoherentVoltage,
                TargetMinGainDb = 26.0,
                TargetMaxNfDb = 3.5,
                TargetMinIip3Dbm = -5.0,
                TargetMaxVswr = 1.8
            }),
            Stages = new List<Stage>
            {
                new() { Id = "fe1", Group = Pick("前端保护", "Protection"), Name = Pick("输入射频电缆", "Input RF Cable"), PartNumber = "SUCOFLEX-104", Vendor = "Huber+Suhner", Kind = StageKind.Cable, GainDb = -0.5, NfDb = 0.5, MaxPinDbm = 36.0, VswrIn = 1.2, VswrOut = 1.2, GainTolDb = 0.2, NfTolDb = 0.1, UnitCost = 220 },
                new() { Id = "fe2", Group = Pick("前端保护", "Protection"), Name = Pick("PIN 大功率限幅器", "High-Power PIN Limiter"), PartNumber = "VLM-183+", Vendor = "Mini-Circuits", Kind = StageKind.Limiter, GainDb = -0.7, NfDb = 0.7, Oip3Dbm = 38.0, Oip2Dbm = 68.0, Op1dbDbm = 14.0, MaxPinDbm = 33.0, VswrIn = 1.4, VswrOut = 1.4, GainTolDb = 0.3, NfTolDb = 0.2, UnitCost = 180 },
                new() { Id = "fe3", Group = Pick("前端滤波", "Preselector"), Name = Pick("预选带通滤波器", "Preselector BPF"), PartNumber = "BPF-6-12G", Vendor = "Custom", Kind = StageKind.Filter, FilterType = FilterType.BandPass, GainDb = -1.5, NfDb = 1.5, MaxPinDbm = 30.0, VswrIn = 1.45, VswrOut = 1.45, FilterPassbandStartMhz = 6000.0, FilterPassbandStopMhz = 12000.0, FilterRejectionDb = 50.0, GainTolDb = 0.4, NfTolDb = 0.2, UnitCost = 240 },
                new() { Id = "fe4", Group = Pick("低噪放大", "LNA"), Name = Pick("一级超低噪 LNA", "1st-Stage Ultra-Low-NF LNA"), PartNumber = "TGA2525", Vendor = "Qorvo", Kind = StageKind.Amplifier, GainDb = 20.0, NfDb = 1.4, Oip3Dbm = 29.0, Oip2Dbm = 48.0, Op1dbDbm = 17.0, MaxPinDbm = 15.0, VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.25, Oip3TolDb = 1.5, DcVoltageV = 4.0, DcCurrentMa = 75.0, UnitCost = 420 },
                new() { Id = "fe5", Group = Pick("级间匹配", "Interstage"), Name = Pick("固定匹配衰减", "Interstage Pad"), PartNumber = "GAT-2+", Vendor = "Mini-Circuits", Kind = StageKind.Attenuator, AttenuatorType = AttenuatorType.Fixed, GainDb = -2.0, NfDb = 2.0, MaxPinDbm = 27.0, VswrIn = 1.15, VswrOut = 1.15, GainTolDb = 0.2, NfTolDb = 0.1, UnitCost = 35 },
                new() { Id = "fe6", Group = Pick("低噪放大", "LNA"), Name = Pick("二级驱动放大", "2nd-Stage Driver Amp"), PartNumber = "HMC462", Vendor = "ADI", Kind = StageKind.Amplifier, GainDb = 15.0, NfDb = 2.6, Oip3Dbm = 33.0, Oip2Dbm = 52.0, Op1dbDbm = 20.0, MaxPinDbm = 15.0, VswrIn = 1.45, VswrOut = 1.45, GainTolDb = 0.5, NfTolDb = 0.3, Oip3TolDb = 1.5, DcVoltageV = 5.0, DcCurrentMa = 120.0, UnitCost = 340 }
            },
            States = new List<OperatingState>
            {
                OperatingState.Nominal("fe-nom", Pick("常温标称态", "Nominal (25°C)")),
                strongSig,
                hotCorner
            },
            ActiveState = 0
        };
    }
}
