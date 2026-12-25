using RFPlanner.Core.Models;

namespace RFPlanner.Core.Storage;

public sealed partial class ComponentLibrary
{
    private delegate void AddCatalogEntry(string id, string vendor, string freq, string notes, Stage st, string matchingNotes = "");

    /// <summary>
    /// Extended catalog of datasheet-verified real RF/microwave components across international
    /// (ADI, Qorvo, Mini-Circuits, Marki, TI, pSemi, MACOM, Skyworks) and domestic Chinese
    /// (中电宏业, 芯谷微电子, 国博电子, 臻镭科技) vendors.
    /// Every part carries a stable ID so existing local SQLite databases upgrade idempotently
    /// without overwriting user-edited rows.
    /// </summary>
    private static void AppendExtendedVerifiedCatalog(AddCatalogEntry add)
    {
        void Amp(string id, string vendor, string pn, string name, string group, string freq,
            double g, double nf, double? oip3, double? op1, double? maxPin, double vswr,
            double vdc, double ma, string notes, string match = "")
        {
            var s = Stage.DefaultForKind(StageKind.Amplifier, id);
            s.Group = group; s.Name = name; s.PartNumber = pn;
            s.GainDb = g; s.NfDb = nf; s.Oip3Dbm = oip3; s.Oip2Dbm = oip3.HasValue ? oip3.Value + 18.0 : null;
            s.Op1dbDbm = op1; s.MaxPinDbm = maxPin;
            s.VswrIn = vswr; s.VswrOut = vswr; s.DcVoltageV = vdc; s.DcCurrentMa = ma;
            add(id, vendor, freq, notes, s, match);
        }

        void Mix(string id, string vendor, string pn, string name, string group, string freq,
            double clDb, double nf, double? oip3, double? op1, double loMhz, double loDrv,
            MixerSpurTablePreset preset, string notes)
        {
            var s = Stage.DefaultForKind(StageKind.Mixer, id);
            s.Group = group; s.Name = name; s.PartNumber = pn;
            s.GainDb = -Math.Abs(clDb); s.NfDb = nf; s.Oip3Dbm = oip3; s.Oip2Dbm = oip3.HasValue ? oip3.Value + 26.0 : null;
            s.Op1dbDbm = op1; s.MaxPinDbm = Math.Max(loDrv + 6.0, op1.HasValue ? Math.Ceiling(op1.Value + Math.Abs(clDb) + 1.0) : loDrv + 6.0); s.VswrIn = 1.75; s.VswrOut = 1.75;
            s.Mixer = new MixerSpec
            {
                LoFreqMhz = loMhz,
                Mode = MixerMode.HighSideDown,
                NfMode = MixerNfMode.Ssb,
                LoDriveDbm = loDrv,
                SpurTable = MixerSpurTable.FromPreset(preset)
            };
            add(id, vendor, freq, notes, s);
        }

        void Flt(string id, string vendor, string pn, string name, string group, string freq,
            FilterType ft, double ilDb, double? fStartMhz, double? fStopMhz, double rejDb,
            double vswr, string notes)
        {
            var s = Stage.DefaultForKind(StageKind.Filter, id);
            s.Group = group; s.Name = name; s.PartNumber = pn; s.FilterType = ft;
            s.GainDb = -Math.Abs(ilDb); s.NfDb = Math.Abs(ilDb);
            s.FilterPassbandStartMhz = fStartMhz; s.FilterPassbandStopMhz = fStopMhz; s.FilterRejectionDb = rejDb;
            s.VswrIn = vswr; s.VswrOut = vswr; s.MaxPinDbm = 33.0;
            add(id, vendor, freq, notes, s);
        }

        void Sw(string id, string vendor, string pn, string name, string group, string freq,
            SwitchType swType, double ilDb, double? oip3, double? op1, double? maxPin, double vswr, string notes)
        {
            var s = Stage.DefaultForKind(StageKind.Switch, id);
            s.Group = group; s.Name = name; s.PartNumber = pn; s.SwitchType = swType;
            s.GainDb = -Math.Abs(ilDb); s.NfDb = Math.Abs(ilDb);
            s.Oip3Dbm = oip3; s.Oip2Dbm = oip3.HasValue ? oip3.Value + 24.0 : null;
            s.Op1dbDbm = op1; s.MaxPinDbm = maxPin;
            s.VswrIn = vswr; s.VswrOut = vswr;
            add(id, vendor, freq, notes, s);
        }

        void Att(string id, string vendor, string pn, string name, string group, string freq,
            AttenuatorType at, double stepDb, double ilDb, double? oip3, double? op1, double? maxPin,
            double vswr, double vdc, double ma, string notes)
        {
            var s = Stage.DefaultForKind(StageKind.Attenuator, id);
            s.Group = group; s.Name = name; s.PartNumber = pn;
            s.AttenuatorType = at; s.AttenStepDb = stepDb;
            s.GainDb = -Math.Abs(ilDb); s.NfDb = Math.Abs(ilDb);
            s.Oip3Dbm = oip3; s.Oip2Dbm = oip3.HasValue ? oip3.Value + 26.0 : null;
            s.Op1dbDbm = op1; s.MaxPinDbm = maxPin;
            s.VswrIn = vswr; s.VswrOut = vswr; s.DcVoltageV = vdc; s.DcCurrentMa = ma;
            add(id, vendor, freq, notes, s);
        }

        void Eq(string id, string vendor, string pn, string name, string freq, double ilDb, double slopeDb, string notes)
        {
            var s = Stage.DefaultForKind(StageKind.Equalizer, id);
            s.Group = "幅频校正"; s.Name = name; s.PartNumber = pn;
            s.GainDb = -Math.Abs(ilDb); s.NfDb = Math.Abs(ilDb);
            s.EqualizerSlopeDb = slopeDb;
            s.VswrIn = 1.4; s.VswrOut = 1.4; s.MaxPinDbm = 27.0;
            add(id, vendor, freq, notes, s);
        }

        void Lim(string id, string vendor, string pn, string name, string freq,
            double ilDb, double op1, double maxPin, string notes)
        {
            var s = Stage.DefaultForKind(StageKind.Limiter, id);
            s.Group = "射频前端"; s.Name = name; s.PartNumber = pn;
            s.GainDb = -Math.Abs(ilDb); s.NfDb = Math.Abs(ilDb);
            s.Op1dbDbm = op1; s.MaxPinDbm = maxPin; s.Oip3Dbm = op1 + 20.0; s.Oip2Dbm = op1 + 45.0;
            s.VswrIn = 1.45; s.VswrOut = 1.45;
            add(id, vendor, freq, notes, s);
        }

        void Spl(string id, string vendor, string pn, string name, string freq, SplitterType st, double ilDb, string notes)
        {
            var s = Stage.DefaultForKind(StageKind.Splitter, id);
            s.Group = "功分网络"; s.Name = name; s.PartNumber = pn; s.SplitterType = st;
            s.GainDb = -Math.Abs(ilDb); s.NfDb = Math.Abs(ilDb);
            s.VswrIn = 1.4; s.VswrOut = 1.4; s.MaxPinDbm = 30.0;
            add(id, vendor, freq, notes, s);
        }

        void Cpl(string id, string vendor, string pn, string name, string freq, double ilDb, double couplingDb, string notes)
        {
            var s = Stage.DefaultForKind(StageKind.Coupler, id);
            s.Group = "自检监测"; s.Name = name; s.PartNumber = pn;
            s.GainDb = -Math.Abs(ilDb); s.NfDb = Math.Abs(ilDb);
            s.CouplerCouplingDb = couplingDb;
            s.VswrIn = 1.3; s.VswrOut = 1.3; s.MaxPinDbm = 33.0;
            add(id, vendor, freq, notes, s);
        }

        // =========================================================================
        // 1. ADI (Analog Devices / Hittite) — Extended Microwave & Broadband Lineup
        // =========================================================================
        Amp("lib-adi-hmc8411", "ADI", "HMC8411", "宽带高线性 LNA", "射频前端", "0.01–10 GHz",
            15.5, 1.7, 34.0, 19.5, 15.0, 1.45, 5.0, 55.0, "高 OIP3 +34 dBm GaAs pHEMT 宽带低噪放", "片内 50 Ω 匹配，单电源 5V 供电");
        Amp("lib-adi-hmc753", "ADI", "HMC753", "1-11G 低噪声放大", "射频前端", "1–11 GHz",
            16.5, 1.5, 30.0, 18.0, 12.0, 1.45, 5.0, 55.0, "1.5 dB 低噪宽带 GaAs pHEMT LNA");
        Amp("lib-adi-hmc565", "ADI", "HMC565LC5", "6-20G 超宽带 LNA", "射频前端", "6–20 GHz",
            21.0, 2.5, 20.0, 10.0, 5.0, 1.6, 3.0, 53.0, "6–20 GHz 21 dB 高增益宽带低噪放 (LC5)");
        Amp("lib-adi-hmc903", "ADI", "HMC903LP3E", "6-17G 低噪声放大", "射频前端", "6–17 GHz",
            18.5, 1.7, 25.0, 14.0, 10.0, 1.5, 3.5, 80.0, "1.7 dB X/Ku 波段自偏置 pHEMT LNA");
        Amp("lib-adi-hmc788a", "ADI", "HMC788A", "10G 宽带增益模块", "输出驱动", "0.01–10 GHz",
            14.0, 6.0, 33.0, 20.0, 15.0, 1.45, 5.0, 76.0, "DC–10 GHz +20 dBm P1dB 通用驱动放大器");
        Amp("lib-adi-hmc637a", "ADI", "HMC637A", "DC-6G 1W 分布式 PA", "末级功放", "DC–6 GHz",
            14.0, 4.5, 42.0, 29.0, 22.0, 1.5, 12.0, 400.0, "宽带 +42 dBm OIP3 分布式功率驱动放大器");
        Amp("lib-adi-hmc659", "ADI", "HMC659", "DC-15G 分布式功放", "末级功放", "DC–15 GHz",
            19.0, 2.5, 35.0, 27.5, 20.0, 1.55, 8.0, 300.0, "DC–15 GHz 19 dB 高增益分布式驱动/功放");
        Amp("lib-adi-hmc998a", "ADI", "HMC998A", "DC-22G 2W 分布式 PA", "末级功放", "DC–22 GHz",
            14.5, 2.8, 43.0, 31.0, 23.0, 1.6, 15.0, 500.0, "DC–22 GHz +43 dBm OIP3 超宽带 GaAs 分布式功放");

        Mix("lib-adi-hmc1048a", "ADI", "HMC1048A", "2-18G 双平衡混频器", "下变频段", "2.25–18 GHz",
            10.0, 10.0, 11.0, 4.0, 11200.0, 13.0, MixerSpurTablePreset.Level13DoubleBalanced, "2.25–18 GHz 无源双平衡混频器 (IF DC–4 GHz)");
        Mix("lib-adi-ltc5552", "ADI", "LTC5552", "3-20G 宽带混频器", "下变频段", "3–20 GHz",
            8.0, 11.7, 10.0, 4.0, 11200.0, 0.0, MixerSpurTablePreset.ActiveGilbertCell, "3–20 GHz 集成 0 dBm LO 缓冲宽带混频器 (IF DC–6 GHz)");
        Mix("lib-adi-hmc220b", "ADI", "HMC220B", "5-12G 双平衡混频器", "下变频段", "5–12 GHz",
            8.5, 8.5, 7.5, 2.0, 9200.0, 13.0, MixerSpurTablePreset.Level13DoubleBalanced, "5–12 GHz 紧凑型 GaAs 无源基波混频器");
        Mix("lib-adi-hmc553a", "ADI", "HMC553A", "6-14G 高线性混频器", "下变频段", "6–14 GHz",
            9.0, 9.0, 12.0, 5.0, 11200.0, 13.0, MixerSpurTablePreset.Level13DoubleBalanced, "6–14 GHz IIP3 +21 dBm 双平衡混频器");
        Mix("lib-adi-hmc525a", "ADI", "HMC525A", "4-8.5G 镜像抑制 I/Q 混频", "下变频段", "4–8.5 GHz",
            8.5, 10.5, 10.5, 4.5, 7200.0, 15.0, MixerSpurTablePreset.Level13DoubleBalanced, "4–8.5 GHz C/X 波段无源 I/Q 镜像抑制混频器");

        Sw("lib-adi-adrf5024", "ADI", "ADRF5024", "44G 毫米波 SPDT 开关", "输入切换", "0.1–44 GHz",
            SwitchType.Spdt, 1.0, 49.0, 26.0, 28.0, 1.4, "0.1–44 GHz 硅基低插损反射型 SPDT 开关");
        Sw("lib-adi-adrf5045", "ADI", "ADRF5045", "30G 宽带 SP4T 开关", "开关矩阵", "0.00001–30 GHz",
            SwitchType.Sp4t, 2.4, 47.6, 23.6, 27.0, 1.5, "9 kHz–30 GHz 硅基非反射四选一开关");
        Sw("lib-adi-hmc849a", "ADI", "HMC849A", "6G 高隔离 SPDT 开关", "输入切换", "DC–6 GHz",
            SwitchType.Spdt, 0.8, 51.2, 31.0, 33.0, 1.3, "DC–6 GHz 高隔离 (>60 dB) 非反射 SPDT");

        Att("lib-adi-hmc1018a", "ADI", "HMC1018A", "30G 5位 1dB 宽带 DSA", "增益控制", "0.1–30 GHz",
            AttenuatorType.Dsa, 1.0, 5.0, 38.0, 19.0, 27.0, 1.55, 3.3, 4.0, "0.1–30 GHz 31 dB (1 dB 步进) 宽带数字衰减器");
        Att("lib-adi-hmc941a", "ADI", "HMC941A", "30G 5位 0.5dB DSA", "增益控制", "0.1–30 GHz",
            AttenuatorType.Dsa, 0.5, 4.0, 41.0, 20.0, 27.0, 1.5, 3.3, 4.0, "0.1–30 GHz 15.5 dB (0.5 dB 步进) 宽带数字衰减器");
        Att("lib-adi-hmc812a", "ADI", "HMC812A", "5-30G 吸收型 VVA", "增益控制", "5–30 GHz",
            AttenuatorType.Vva, 0.5, 5.0, 36.0, 20.0, 27.0, 1.55, 5.0, 1.0, "5–30 GHz 30 dB 连续可调模拟压控衰减器");

        // =========================================================================
        // 2. Qorvo (TriQuint / Custom MMIC) — Ultra-LNA, X/Ka PA, Limiters, Switches
        // =========================================================================
        Amp("lib-qorvo-qpl9057", "Qorvo", "QPL9057", "0.54dB 极低噪 LNA", "射频前端", "0.6–4.2 GHz",
            22.8, 0.54, 32.0, 17.0, 15.0, 1.4, 5.0, 50.0, "0.54 dB 极低噪声平坦增益 GaAs pHEMT LNA");
        Amp("lib-qorvo-qpa2609", "Qorvo", "QPA2609", "7-14G 高增益 LNA", "射频前端", "7–14 GHz",
            26.0, 1.1, 25.0, 18.0, 10.0, 1.5, 3.5, 90.0, "X/Ku 波段 1.1 dB NF / 26 dB 高增益低噪放");
        Amp("lib-qorvo-cmd319c3", "Qorvo", "CMD319C3", "X波段超低噪 LNA", "射频前端", "8–12 GHz",
            20.0, 0.92, 22.5, 16.0, 10.0, 1.5, 3.0, 52.0, "8–12 GHz 0.92 dB 雷达接收前端专用 LNA");
        Amp("lib-qorvo-cmd240p4", "Qorvo", "CMD240P4", "DC-22G 分布式低噪放", "射频前端", "DC–22 GHz",
            15.0, 2.2, 26.0, 19.0, 15.0, 1.55, 5.0, 105.0, "DC–22 GHz 2.2 dB 低噪声分布式放大器");
        Amp("lib-qorvo-tga2595", "Qorvo", "TGA2595", "Ka波段 8W GaN PA", "末级功放", "27.5–31 GHz",
            21.0, 6.0, 44.0, 37.5, 22.0, 1.65, 20.0, 1200.0, "Ka 波段卫星通信 8W (39 dBm Psat) GaN 功放");
        Lim("lib-qorvo-tgl2201", "Qorvo", "TGL2201", "2-12G 双级 VPIN 限幅器", "2–12 GHz",
            0.7, 16.0, 37.0, "37 dBm (5W CW) 高功率无源 VPIN 前端保护限幅器");
        Sw("lib-qorvo-qpc6044", "Qorvo", "QPC6044", "6G 高隔离 SP4T 开关", "开关矩阵", "0.005–6 GHz",
            SwitchType.Sp4t, 1.2, 59.8, 30.0, 33.0, 1.35, "5 MHz–6 GHz +61 dBm IIP3 吸收型四选一开关");

        // =========================================================================
        // 3. Mini-Circuits — Complete LTCC Filter Suite + Ultra-LNAs + Equalizers + Limiters
        // =========================================================================
        Flt("lib-mcl-lfcn1000", "Mini-Circuits", "LFCN-1000+", "1.0G LTCC 低通滤波", "中频通道", "DC–1000 MHz",
            FilterType.LowPass, 1.0, null, 1000.0, 30.0, 1.35, "DC–1000 MHz 10W 贴片 LTCC 低通滤波器");
        Flt("lib-mcl-lfcn1800", "Mini-Circuits", "LFCN-1800+", "1.8G LTCC 低通滤波", "中频通道", "DC–1800 MHz",
            FilterType.LowPass, 1.0, null, 1800.0, 30.0, 1.35, "DC–1800 MHz 10W 贴片 LTCC 低通滤波器");
        Flt("lib-mcl-lfcn3800", "Mini-Circuits", "LFCN-3800+", "3.9G LTCC 低通滤波", "中频通道", "DC–3900 MHz",
            FilterType.LowPass, 1.4, null, 3900.0, 30.0, 1.4, "DC–3900 MHz 8W 贴片 LTCC 低通滤波器");
        Flt("lib-mcl-lfcn6000", "Mini-Circuits", "LFCN-6000+", "6.0G LTCC 低通滤波", "射频滤波", "DC–6000 MHz",
            FilterType.LowPass, 1.5, null, 6000.0, 30.0, 1.45, "DC–6000 MHz 9W 贴片 LTCC 低通滤波器");
        Flt("lib-mcl-hfcn1200", "Mini-Circuits", "HFCN-1200+", "1.2G LTCC 高通滤波", "中频通道", "1.22–4.6 GHz",
            FilterType.HighPass, 1.5, 1220.0, null, 30.0, 1.4, "1220–4600 MHz 贴片 LTCC 高通滤波器");
        Flt("lib-mcl-hfcn3800", "Mini-Circuits", "HFCN-3800+", "4.25G LTCC 高通滤波", "射频前端", "4.25–10 GHz",
            FilterType.HighPass, 1.5, 4250.0, null, 30.0, 1.45, "4.25–10 GHz 7W 贴片 LTCC 高通滤波器");
        Flt("lib-mcl-hfcn6010", "Mini-Circuits", "HFCN-6010+", "6.3G LTCC 高通滤波", "射频前端", "6.3–15 GHz",
            FilterType.HighPass, 1.6, 6300.0, null, 30.0, 1.45, "6.3–15 GHz 贴片 LTCC 微波高通滤波器");
        Flt("lib-mcl-bfcn2450", "Mini-Circuits", "BFCN-2450+", "2.45G LTCC 带通滤波", "射频前端", "2400–2550 MHz",
            FilterType.BandPass, 2.0, 2400.0, 2550.0, 35.0, 1.5, "2.4–2.55 GHz ISM/S 波段 LTCC 带通滤波器");
        Flt("lib-mcl-bfcn3600", "Mini-Circuits", "BFCN-3600+", "3.6G LTCC 带通滤波", "一中频通道", "3300–3900 MHz",
            FilterType.BandPass, 2.0, 3300.0, 3900.0, 35.0, 1.5, "3.3–3.9 GHz 平坦群时延 LTCC 带通滤波器");
        Flt("lib-mcl-bfcn7500", "Mini-Circuits", "BFCN-7500+", "7.5G LTCC 带通滤波", "射频前端", "7450–7650 MHz",
            FilterType.BandPass, 2.0, 7450.0, 7650.0, 35.0, 1.5, "7.45–7.65 GHz C/X 波段 LTCC 带通滤波器");

        Amp("lib-mcl-pga103", "Mini-Circuits", "PGA-103+", "超高线性低噪放", "射频前端", "0.05–4 GHz",
            20.0, 0.6, 44.0, 22.0, 15.0, 1.45, 5.0, 97.0, "0.6 dB NF / +44 dBm OIP3 经典 E-pHEMT 放大器", "低频 100 MHz 以下需加阻容稳定网络");
        Amp("lib-mcl-psa45043", "Mini-Circuits", "PSA4-5043+", "0.75dB 宽带 LNA", "射频前端", "0.05–4 GHz",
            18.4, 0.75, 33.5, 18.0, 13.0, 1.45, 5.0, 56.0, "SOT-343 超小封装 0.75 dB 低噪放");
        Amp("lib-mcl-ava183a", "Mini-Circuits", "AVA-183A+", "5-18G 微波驱动放大", "输出驱动", "5–18 GHz",
            13.4, 4.5, 28.0, 19.0, 14.0, 1.55, 5.0, 120.0, "5–18 GHz 内置隔直与偏置单电源 5V 宽带放大器");
        Mix("lib-mcl-ade1", "Mini-Circuits", "ADE-1+", "500M 中频双平衡混频", "二次变频", "0.0005–0.5 GHz",
            5.5, 6.0, 10.0, 1.0, 300.0, 7.0, MixerSpurTablePreset.Level7DoubleBalanced, "0.5–500 MHz 经典 Level 7 低成本中频混频器");
        Att("lib-mcl-dat31r5a", "Mini-Circuits", "DAT-31R5A+", "4G 6位 0.5dB DSA", "增益控制", "DC–4 GHz",
            AttenuatorType.Dsa, 0.5, 1.4, 50.0, 22.6, 26.0, 1.3, 3.0, 1.0, "DC–4 GHz 31.5 dB 0.5 dB 步进串/并口 DSA");
        Eq("lib-mcl-eqy2", "Mini-Circuits", "EQY-2-24+", "2dB 宽带均衡器", "DC–20 GHz", 1.5, 2.1, "DC–20 GHz 2.1 dB 正斜率 MMIC 均衡器");
        Eq("lib-mcl-eqy8", "Mini-Circuits", "EQY-8-24+", "8dB 宽带均衡器", "DC–20 GHz", 4.5, 8.3, "DC–20 GHz 8.3 dB 正斜率 MMIC 均衡器");
        Eq("lib-mcl-eqy10", "Mini-Circuits", "EQY-10-24+", "10dB 宽带均衡器", "DC–20 GHz", 5.5, 10.2, "DC–20 GHz 10.2 dB 大斜率 MMIC 均衡器");
        Lim("lib-mcl-rlm63", "Mini-Circuits", "RLM-63-2W+", "6G 2W 接收保护限幅", "0.03–6 GHz",
            0.6, 12.0, 32.0, "30 MHz–6 GHz 2W (+32 dBm) 贴片前端限幅器");

        // =========================================================================
        // 4. Marki Microwave — Extended Mixers, Splitters & Broadband Couplers
        // =========================================================================
        Mix("lib-marki-mm10312h", "Marki", "MM1-0312H", "3-12G 高线性混频器", "下变频段", "3–12 GHz",
            7.5, 8.0, 13.5, 6.5, 9200.0, 17.0, MixerSpurTablePreset.Level17TripleBalanced, "3–12 GHz Level 17 高阻挡宽带双平衡混频器");
        Mix("lib-marki-mm10626h", "Marki", "MM1-0626H", "6-26.5G 宽带混频器", "下变频段", "6–26.5 GHz",
            7.7, 8.0, 14.3, 7.0, 14000.0, 17.0, MixerSpurTablePreset.Level17TripleBalanced, "6–26.5 GHz IIP3 +22 dBm 高线性毫米波混频器");
        Mix("lib-marki-t306", "Marki", "T3-06", "1-6G 三平衡高线性混频", "二次变频", "1–6 GHz",
            7.0, 7.5, 23.0, 13.0, 3600.0, 18.0, MixerSpurTablePreset.Level17TripleBalanced, "1–6 GHz 超高 IIP3 测试级三平衡混频器");
        Spl("lib-marki-pd0426", "Marki", "PD-0426", "4-26.5G 二功分器", "4–26.5 GHz",
            SplitterType.Way2, 3.8, "4–26.5 GHz 宽带低附损 Wilkinson 二功分");
        Cpl("lib-marki-c100226", "Marki", "C10-0226", "2-26.5G 10dB 耦合器", "2–26.5 GHz",
            1.6, 10.0, "2–26.5 GHz 宽带高方向性 10 dB 定向耦合器");
        Cpl("lib-marki-c200226", "Marki", "C20-0226", "2-26.5G 20dB 耦合器", "2–26.5 GHz",
            1.1, 20.0, "2–26.5 GHz 宽带低直通插损 20 dB 定向耦合器");

        // =========================================================================
        // 5. TI (Texas Instruments) — Additional Gain Blocks
        // =========================================================================
        Amp("lib-ti-trf37c73", "TI", "TRF37C73", "17dB 宽带增益模块", "射频放大", "0.001–6 GHz",
            17.0, 3.5, 28.5, 16.0, 12.0, 1.4, 3.3, 55.0, "1–6000 MHz 3.3V 平坦增益 17 dB 模块");
        Amp("lib-ti-trf37c75", "TI", "TRF37C75", "高线性 18dB 增益模块", "中频/射频驱动", "0.04–4 GHz",
            18.0, 3.5, 34.0, 18.5, 14.0, 1.35, 5.0, 80.0, "40–4000 MHz 5V +34 dBm OIP3 高线性驱动");

        // =========================================================================
        // 6. pSemi (Peregrine) — UltraCMOS Switches & High-Linearity DSAs
        // =========================================================================
        Att("lib-psemi-pe43712", "pSemi", "PE43712", "6G 7位 0.25dB DSA", "增益控制", "0.00001–6 GHz",
            AttenuatorType.Dsa, 0.25, 1.3, 55.7, 25.7, 28.0, 1.3, 3.3, 0.5, "9 kHz–6 GHz IIP3 +57 dBm UltraCMOS 高线性 DSA");
        Sw("lib-psemi-pe42524", "pSemi", "PE42524", "40G UltraCMOS SPDT", "输入切换", "0.01–40 GHz",
            SwitchType.Spdt, 1.4, 49.6, 28.0, 31.0, 1.4, "10 MHz–40 GHz 超宽带 UltraCMOS SPDT 开关");
        Sw("lib-psemi-pe42542", "pSemi", "PE42542", "18G 高线性 SP4T 开关", "开关矩阵", "0.00001–18 GHz",
            SwitchType.Sp4t, 1.6, 56.4, 30.0, 33.0, 1.45, "9 kHz–18 GHz IIP3 +58 dBm UltraCMOS SP4T");

        // =========================================================================
        // 7. MACOM — Broadband Microwave LNAs, mmW Amps & PIN Limiters
        // =========================================================================
        Amp("lib-macom-maal011130", "MACOM", "MAAL-011130", "2-18G 1.4dB 宽带 LNA", "射频前端", "2–18 GHz",
            20.0, 1.4, 23.0, 14.0, 10.0, 1.5, 3.3, 60.0, "2–18 GHz 1.4 dB 低噪声宽带 GaAs LNA");
        Amp("lib-macom-maam011109", "MACOM", "MAAM-011109", "40G 超宽带通用放大", "输出驱动", "0.01–40 GHz",
            14.0, 3.5, 24.0, 17.0, 13.0, 1.6, 5.0, 100.0, "10 MHz–40 GHz 宽带/毫米波通用放大器");
        Lim("lib-macom-madl011021", "MACOM", "MADL-011021", "6G PIN-肖特基限幅器", "0.01–6 GHz",
            0.5, 15.0, 36.0, "10 MHz–6 GHz 低插损反并联 PIN-Schottky 限幅器");

        // =========================================================================
        // 8. Skyworks — Ultra-LNA, High-Power Switches & Infrastructure DSAs
        // =========================================================================
        Amp("lib-sky-67151", "Skyworks", "SKY67151-396LF", "0.45dB 极低噪 LNA", "射频前端", "0.7–3.8 GHz",
            19.0, 0.45, 36.0, 20.0, 15.0, 1.4, 5.0, 70.0, "0.7–3.8 GHz 0.25–0.70 dB 超低噪高线性 LNA");
        Sw("lib-sky-13370", "Skyworks", "SKY13370-374LF", "6G 高功率 SPDT 开关", "输入切换", "0.5–6 GHz",
            SwitchType.Spdt, 0.7, 54.3, 33.0, 35.0, 1.3, "0.5–6 GHz 0.7 dB 插损 IIP3 +55 dBm 高功率 SPDT");
        Att("lib-sky-12347", "Skyworks", "SKY12347-362LF", "3G 6位 0.5dB DSA", "增益控制", "DC–3 GHz",
            AttenuatorType.Dsa, 0.5, 1.8, 46.2, 22.2, 26.0, 1.35, 3.3, 1.0, "DC–3 GHz 基站级 31.5 dB 6位数控衰减器");

        // =========================================================================
        // 9. 北京中电宏业 (CEMAX) — Extended Verified Domestic Lineup
        // =========================================================================
        Amp("lib-zdhy-zdh9098", "中电宏业", "ZDH9098", "带旁路极低噪 LNA", "射频前端", "0.5–4 GHz",
            20.0, 0.7, 33.0, 22.0, 16.0, 1.45, 5.0, 65.0, "国产 0.5–4 GHz 内置 Bypass 旁路低噪放 (DFN2×2)");
        Amp("lib-zdhy-zdh3043", "中电宏业", "ZDH3043", "0.1-5G 低噪放 LNA", "射频前端", "0.1–5 GHz",
            20.0, 0.8, 32.0, 18.0, 15.0, 1.45, 5.0, 60.0, "国产 0.1–5 GHz 0.8 dB 宽带 LNA (SOT343)");
        Amp("lib-zdhy-zdh9025", "中电宏业", "ZDH9025", "0.4dB 超低噪 LNA", "射频前端", "0.5–3 GHz",
            21.0, 0.4, 32.0, 19.0, 15.0, 1.4, 5.0, 55.0, "国产 0.5–3 GHz 0.4 dB 超低噪声放大器 (DFN2×2)");
        Amp("lib-zdhy-zdh9251", "中电宏业", "ZDH9251", "L波段极低噪 LNA", "射频前端", "0.9–1.5 GHz",
            20.0, 0.44, 32.0, 20.0, 15.0, 1.35, 5.0, 60.0, "国产 900–1500 MHz 0.44 dB 极低噪 LNA");
        Amp("lib-zdhy-zdh3027", "中电宏业", "ZDH3027", "高增益宽带 LNA", "射频前端", "0.005–3.7 GHz",
            24.0, 0.9, 34.0, 21.0, 15.0, 1.45, 5.0, 75.0, "国产 5 MHz–3.7 GHz 24 dB 高增益低噪放 (SOT89)");
        Amp("lib-zdhy-zdh9018", "中电宏业", "ZDH9018", "高线性宽带增益级", "中频/射频驱动", "0.03–4.5 GHz",
            16.0, 1.7, 38.0, 21.0, 16.0, 1.4, 5.0, 85.0, "国产 30 MHz–4.5 GHz +38 dBm OIP3 增益模块 (SOT89)");
        Amp("lib-zdhy-zdh3003", "中电宏业", "ZDH3003", "超高 OIP3 驱动放大", "中频/射频驱动", "DC–3 GHz",
            18.0, 2.4, 41.0, 22.0, 16.0, 1.35, 5.0, 100.0, "国产 DC–3 GHz +41 dBm OIP3 高线性驱动 (SOT89)");
        Amp("lib-zdhy-zdh6006", "中电宏业", "ZDH6006", "DC-6G 通用增益模块", "射频放大", "DC–6 GHz",
            20.0, 2.0, 32.0, 18.0, 14.0, 1.45, 5.0, 70.0, "国产 DC–6 GHz 20 dB / 2.0 dB NF 放大器 (SOT89)");
        Amp("lib-zdhy-zdh1012", "中电宏业", "ZDH1012", "1W 射频功率放大", "末级功放", "DC–1 GHz",
            18.0, 5.0, 44.0, 32.0, 22.0, 1.5, 5.0, 450.0, "国产 DC–1 GHz 32 dBm (1.6W) 功放 (SOT89)");
        Amp("lib-zdhy-zdh1060", "中电宏业", "ZDH1060", "6W 高增益射频 PA", "末级功放", "DC–1 GHz",
            37.0, 5.5, 48.0, 38.0, 15.0, 1.5, 12.0, 1100.0, "国产 DC–1 GHz 37 dB / 38 dBm 高增益功放 (QFN8×8)");
        Sw("lib-zdhy-zdh5630n", "中电宏业", "ZDH5630N", "0.3dB SOI SPDT 开关", "输入切换", "DC–6 GHz",
            SwitchType.Spdt, 0.3, 55.0, 32.0, 34.0, 1.2, "国产 DC–6 GHz 0.27 dB 超低插损 SOI SPDT");
        Sw("lib-zdhy-zdh5408", "中电宏业", "ZDH5408", "8.5G 高功率 SPDT", "输入切换", "DC–8.5 GHz",
            SwitchType.Spdt, 0.7, 54.0, 33.0, 36.0, 1.3, "国产 DC–8.5 GHz 高功率耐受单刀双掷开关");
        Sw("lib-zdhy-zdh5438", "中电宏业", "ZDH5438", "6G 双刀双掷 DPDT", "开关矩阵", "DC–6 GHz",
            SwitchType.Spdt, 1.0, 52.0, 30.0, 32.0, 1.35, "国产 DC–6 GHz 双刀双掷 (DPDT) 交叉切换开关");
        Sw("lib-zdhy-zdh5374", "中电宏业", "ZDH5374", "低损 6G DPDT 开关", "开关矩阵", "DC–6 GHz",
            SwitchType.Spdt, 0.8, 52.0, 30.0, 32.0, 1.3, "国产 DC–6 GHz 0.7–1.1 dB 低损 DPDT 开关");

        // =========================================================================
        // 10. 合肥芯谷微电子 (IC Valley) — Extended Verified GaAs Driver & PA Lineup
        // =========================================================================
        Amp("lib-xgw-ipa1315b", "芯谷微电子", "IPA-1315B", "Ku波段 5W GaAs PA", "末级功放", "13–15 GHz",
            26.0, 5.5, 45.0, 37.0, 18.0, 1.4, 8.0, 1500.0, "国产 Ku 波段 26 dB / 37 dBm P1dB 高功率 GaAs PA");
        Amp("lib-xgw-ipa0206a", "芯谷微电子", "IPA-0206A", "2-6G GaAs 驱动功放", "输出驱动", "2–6 GHz",
            23.0, 4.5, 34.0, 24.0, 12.0, 1.5, 5.0, 220.0, "国产 2–6 GHz 23 dB / 24 dBm GaAs 驱动放大器");
        Amp("lib-xgw-ipa022022", "芯谷微电子", "IPA-0220-22", "2-20G 超宽带驱动", "输出驱动", "2–20 GHz",
            19.5, 4.5, 31.0, 21.0, 12.0, 1.5, 5.0, 180.0, "国产 2–20 GHz ±0.5 dB 平坦度 GaAs 宽带驱动");
        Amp("lib-xgw-ipa0520e", "芯谷微电子", "IPA-0520E", "5-20G 宽带驱动放大", "输出驱动", "5–20 GHz",
            22.0, 4.5, 30.0, 20.0, 10.0, 1.45, 5.0, 160.0, "国产 5–20 GHz 22 dB 高增益 GaAs 宽带驱动");

        // =========================================================================
        // 11. 南京国博电子 (Nanjing Guobo) — Verified Domestic RF Front-End ICs
        // =========================================================================
        Amp("lib-gb-f235", "国博电子", "F235", "6G 高线性宽带放大", "中频/射频驱动", "0.05–6 GHz",
            20.0, 3.0, 38.0, 21.0, 14.0, 1.4, 5.0, 73.0, "国产 50 MHz–6 GHz +38 dBm OIP3 宽带增益模块");
        Amp("lib-gb-m1005", "国博电子", "M1005", "6位数控增益放大 DVGA", "增益控制", "0.05–4 GHz",
            18.0, 5.5, 38.0, 20.0, 15.0, 1.45, 5.0, 100.0, "国产 50 MHz–4 GHz 0.5 dB 步进 SPI 数控增益放大器");
        Sw("lib-gb-k401", "国博电子", "K401", "4G 高隔离射频开关", "输入切换", "DC–4 GHz",
            SwitchType.Spdt, 1.5, 48.0, 23.0, 27.0, 1.4, "国产 DC–4 GHz >55 dB 高隔离接收链路电子开关");

        // =========================================================================
        // 12. 浙江臻镭科技 (Great Microwave) — Verified Domestic LNA ICs
        // =========================================================================
        Amp("lib-zl-gmb2314", "臻镭科技", "GMB2314", "带旁路低噪声放大器", "射频前端", "0.03–3 GHz",
            21.0, 1.3, 30.0, 16.0, 12.0, 1.45, 3.3, 45.0, "国产 30 MHz–3 GHz 集成 Bypass 旁路低噪放 (3×3)");
        Amp("lib-zl-gm2501", "臻镭科技", "GM2501", "6G 宽带 GaAs LNA", "射频前端", "0.03–6 GHz",
            17.0, 1.1, 29.0, 16.0, 12.0, 1.45, 3.3, 40.0, "国产 30 MHz–6 GHz 1.1 dB 集成使能 GaAs pHEMT LNA");
    }
}
