using RFPlanner.Core.Models;

namespace RFPlanner.Core.Storage;

public sealed partial class ComponentLibrary
{
    public static ComponentLibrary BuiltinBroadbandCatalog()
    {
        var lib = new ComponentLibrary();
        void Add(string id, string vendor, string freq, string notes, Stage st, string matchingNotes = "")
        {
            st.Id = id;
            st.Vendor = vendor;
            var entry = new LibraryEntry
            {
                Id = id,
                Vendor = vendor,
                FreqRange = freq,
                Notes = notes,
                MatchingNotes = matchingNotes,
                Stage = st
            };
            entry.EnsureParsedFreqBounds();
            lib._entries.Add(entry);
        }

        var s = Stage.DefaultForKind(StageKind.Amplifier, "l1");
        s.Group = "射频前端"; s.Name = "宽带低噪放 LNA"; s.PartNumber = "HMC902LP3E";
        s.GainDb = 19.0; s.NfDb = 1.9; s.Oip3Dbm = 28.0; s.Oip2Dbm = 46.0; s.Op1dbDbm = 16.0; s.MaxPinDbm = 10.0; s.VswrIn = 1.5; s.VswrOut = 1.4;
        s.DcVoltageV = 3.5; s.DcCurrentMa = 80.0; s.UnitCost = 420;
        Add("lib-hmc902", "ADI", "5–10 GHz", "低噪 GaAs pHEMT LNA", s, "片内 50 Ω 匹配，建议外接隔直电容 100 pF");

        s = Stage.DefaultForKind(StageKind.Amplifier, "l2");
        s.Group = "前置放大"; s.Name = "超宽带低噪放"; s.PartNumber = "TGA2525";
        s.GainDb = 20.0; s.NfDb = 2.0; s.Oip3Dbm = 29.0; s.Oip2Dbm = 48.0; s.Op1dbDbm = 18.0; s.MaxPinDbm = 12.0; s.VswrIn = 1.6; s.VswrOut = 1.5;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 75.0; s.UnitCost = 390;
        Add("lib-cmd297", "Qorvo", "2–18 GHz", "2–18 GHz 宽带低噪声放大器", s, "宽带内匹配 50 Ω，输入端口 0201 隔直电容");

        s = Stage.DefaultForKind(StageKind.Amplifier, "l3");
        s.Group = "输出驱动"; s.Name = "宽带驱动放大器"; s.PartNumber = "HMC462";
        s.GainDb = 15.0; s.NfDb = 2.8; s.Oip3Dbm = 32.0; s.Oip2Dbm = 50.0; s.Op1dbDbm = 19.0; s.MaxPinDbm = 15.0;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 140.0; s.UnitCost = 360;
        Add("lib-hmc462", "ADI", "2–20 GHz", "分布式宽带放大器", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "l4");
        s.Group = "输出驱动"; s.Name = "高线性宽带驱动"; s.PartNumber = "TGA2590";
        s.GainDb = 22.0; s.NfDb = 4.2; s.Oip3Dbm = 37.0; s.Oip2Dbm = 54.0; s.Op1dbDbm = 26.0; s.MaxPinDbm = 20.0;
        s.DcVoltageV = 20.0; s.DcCurrentMa = 200.0; s.UnitCost = 1280;
        Add("lib-tga2590", "Qorvo", "6–12 GHz", "X 波段高功率 GaN 放大器", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "l6");
        s.Group = "末级功放"; s.Name = "GaN 宽带功放 PA"; s.PartNumber = "QPA2966";
        s.GainDb = 24.0; s.NfDb = 5.5; s.Oip3Dbm = 42.0; s.Oip2Dbm = 62.0; s.Op1dbDbm = 34.0; s.MaxPinDbm = 20.0; s.VswrIn = 1.6; s.VswrOut = 1.6;
        s.DcVoltageV = 28.0; s.DcCurrentMa = 320.0; s.UnitCost = 1850;
        Add("lib-qpa2212", "Qorvo", "2–18 GHz", "2–18 GHz 宽带 GaN 末级发射功放", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "l5");
        s.Group = "中频通道"; s.Name = "高线性中频放大"; s.PartNumber = "ADL5536";
        s.GainDb = 20.0; s.NfDb = 2.6; s.Oip3Dbm = 42.0; s.Oip2Dbm = 62.0; s.Op1dbDbm = 20.0; s.MaxPinDbm = 15.0; s.VswrIn = 1.3; s.VswrOut = 1.3;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 105.0; s.UnitCost = 145;
        Add("lib-adl5536", "ADI", "0.02–1.5 GHz", "高 OIP3 中频驱动", s, "输出端 75 nH 偏置扼流电感 + 50 Ω 隔直");

        s = Stage.DefaultForKind(StageKind.Mixer, "m1");
        s.Group = "下变频段"; s.Name = "宽带双平衡混频器"; s.PartNumber = "MM1-0220HSM";
        s.GainDb = -8.5; s.NfDb = 9.0; s.Oip3Dbm = 15.5; s.Oip2Dbm = 40.0; s.Op1dbDbm = 6.5; s.MaxPinDbm = 20.0;
        s.Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb };
        Add("lib-mm1", "Marki", "2–20 GHz", "超宽带高线性双平衡混频", s, "中频口推荐接 3 dB 匹配衰减或双工器吸收高次谐波");

        s = Stage.DefaultForKind(StageKind.Mixer, "m2");
        s.Group = "下变频段"; s.Name = "宽带双平衡混频器"; s.PartNumber = "LTC5548";
        s.GainDb = -7.5; s.NfDb = 8.0; s.Oip3Dbm = 17.0; s.Oip2Dbm = 44.0; s.Op1dbDbm = 8.5; s.MaxPinDbm = 17.0;
        s.Mixer = new MixerSpec
        {
            LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb,
            LoDriveDbm = 0.0, SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.ActiveGilbertCell)
        };
        Add("lib-ltc5548", "ADI", "2–14 GHz", "集成 0 dBm LO 缓冲与倍频器的宽带双平衡混频器", s);

        s = Stage.DefaultForKind(StageKind.Mixer, "m3");
        s.Group = "二次变频"; s.Name = "中频二次混频器"; s.PartNumber = "ADE-25MH+";
        s.GainDb = -6.5; s.NfDb = 6.8; s.Oip3Dbm = 18.0; s.Oip2Dbm = 48.0; s.Op1dbDbm = 9.0; s.MaxPinDbm = 20.0;
        s.Mixer = new MixerSpec { LoFreqMhz = 1060.0, Mode = MixerMode.LowSideDown, NfMode = MixerNfMode.Ssb };
        Add("lib-ade25", "Mini-Circuits", "0.05–2.5 GHz", "高电平中频下变频混频器", s);

        s = Stage.DefaultForKind(StageKind.Switch, "sw1");
        s.Group = "输入切换"; s.Name = "宽带 SPDT 开关"; s.PartNumber = "ADRF5020";
        s.SwitchType = SwitchType.Spdt;
        s.GainDb = -1.6; s.NfDb = 1.6; s.Oip3Dbm = 50.0; s.Oip2Dbm = 74.0; s.Op1dbDbm = 27.0; s.MaxPinDbm = 30.0;
        Add("lib-adrf5020", "ADI", "0.1–30 GHz", "硅基非反射 SPDT", s);

        s = Stage.DefaultForKind(StageKind.Switch, "sw2");
        s.Group = "开关矩阵"; s.Name = "宽带 SP4T 矩阵开关"; s.PartNumber = "ADRF5044";
        s.SwitchType = SwitchType.Sp4t;
        s.GainDb = -2.4; s.NfDb = 2.4; s.Oip3Dbm = 48.0; s.Oip2Dbm = 72.0; s.Op1dbDbm = 26.0; s.MaxPinDbm = 30.0;
        Add("lib-adrf5044", "ADI", "0.1–30 GHz", "四选一宽带开关矩阵核心", s);

        s = Stage.DefaultForKind(StageKind.Switch, "sw3");
        s.Group = "通道通断"; s.Name = "宽带 SPST 开关"; s.PartNumber = "ADRF5010";
        s.SwitchType = SwitchType.Spst;
        s.GainDb = -1.0; s.NfDb = 1.0; s.Oip3Dbm = 52.0; s.Oip2Dbm = 76.0; s.Op1dbDbm = 27.5; s.MaxPinDbm = 30.0;
        Add("lib-adrf5019", "ADI", "0.1–55 GHz", "硅基非反射超宽带单刀单掷开关", s);

        s = Stage.DefaultForKind(StageKind.Switch, "sw4");
        s.Group = "开关矩阵"; s.Name = "宽带 SP6T 开关"; s.PartNumber = "HMC252AQS24E";
        s.SwitchType = SwitchType.Sp6t;
        s.GainDb = -1.2; s.NfDb = 1.2; s.Oip3Dbm = 46.0; s.Oip2Dbm = 70.0; s.Op1dbDbm = 24.0; s.MaxPinDbm = 27.0;
        Add("lib-adrf5060", "ADI", "DC–3 GHz", "六选一非反射多路切换开关", s);

        s = Stage.DefaultForKind(StageKind.Splitter, "div1");
        s.Group = "开关矩阵"; s.Name = "1分2 宽带功分器"; s.PartNumber = "EP2K+";
        s.SplitterType = SplitterType.Way2;
        s.GainDb = -3.8; s.NfDb = 3.8;
        Add("lib-ep2k", "Mini-Circuits", "5–20 GHz", "MMIC 宽带二功分", s);

        s = Stage.DefaultForKind(StageKind.Splitter, "div3");
        s.Group = "开关矩阵"; s.Name = "1分3 宽带功分器"; s.PartNumber = "EP3K+";
        s.SplitterType = SplitterType.Way3;
        s.GainDb = -5.4; s.NfDb = 5.4;
        Add("lib-ep3k", "Mini-Circuits", "2–18 GHz", "MMIC 宽带三功分", s);

        s = Stage.DefaultForKind(StageKind.Splitter, "div2");
        s.Group = "开关矩阵"; s.Name = "1分4 宽带功分网络"; s.PartNumber = "EP4KA+";
        s.SplitterType = SplitterType.Way4;
        s.GainDb = -7.2; s.NfDb = 7.2;
        Add("lib-ep4ka", "Mini-Circuits", "10.7–31 GHz", "MMIC 宽带四功分", s);

        s = Stage.DefaultForKind(StageKind.Splitter, "div8");
        s.Group = "开关矩阵"; s.Name = "1分8 宽带功分网络"; s.PartNumber = "EP8K+";
        s.SplitterType = SplitterType.Way8;
        s.GainDb = -10.4; s.NfDb = 10.4;
        Add("lib-ep8k", "Mini-Circuits", "2–18 GHz", "宽带八路等幅同相功分", s);

        s = Stage.DefaultForKind(StageKind.Coupler, "cpl1");
        s.Group = "自检监测"; s.Name = "20 dB 定向耦合器"; s.PartNumber = "CPL-20dB";
        s.GainDb = -0.7; s.NfDb = 0.7; s.CouplerCouplingDb = 20.0; s.VswrIn = 1.25; s.VswrOut = 1.25;
        Add("lib-cpl20", "Mini-Circuits", "2–18 GHz", "直通低损监测/自检注入定向耦合器", s);

        s = Stage.DefaultForKind(StageKind.Coupler, "cpl2");
        s.Group = "自检监测"; s.Name = "10 dB 定向耦合器"; s.PartNumber = "CPL-10dB";
        s.GainDb = -1.2; s.NfDb = 1.2; s.CouplerCouplingDb = 10.0; s.VswrIn = 1.3; s.VswrOut = 1.3;
        Add("lib-cpl10", "Marki", "2–18 GHz", "宽带高方向性 10 dB 耦合器", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "att1");
        s.Group = "增益控制"; s.Name = "7位宽带射频数控衰减"; s.PartNumber = "HMC1119";
        s.AttenuatorType = AttenuatorType.Dsa; s.AttenStepDb = 0.25;
        s.GainDb = -4.0; s.NfDb = 4.0; s.Oip3Dbm = 45.0; s.Oip2Dbm = 72.0; s.Op1dbDbm = 22.0; s.MaxPinDbm = 27.0;
        Add("lib-hmc1119", "ADI", "0.1–18 GHz", "0.25 dB 步进 31.75 dB 宽带 DSA", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "att4");
        s.Group = "增益控制"; s.Name = "6位宽带/中频数控衰减"; s.PartNumber = "HMC624ALP4E";
        s.AttenuatorType = AttenuatorType.Dsa; s.AttenStepDb = 0.5;
        s.GainDb = -4.0; s.NfDb = 4.0; s.Oip3Dbm = 52.0; s.Oip2Dbm = 78.0; s.Op1dbDbm = 25.0; s.MaxPinDbm = 30.0;
        Add("lib-hmc624", "ADI", "DC–6 GHz", "0.5 dB 步进 31.5 dB 高线性中频/射频 DSA", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "att5");
        s.Group = "中频通道"; s.Name = "7位中频/宽带数控衰减"; s.PartNumber = "PE43711";
        s.AttenuatorType = AttenuatorType.Dsa; s.AttenStepDb = 0.25;
        s.GainDb = -6.0; s.NfDb = 6.0; s.Oip3Dbm = 50.0; s.Oip2Dbm = 78.0; s.Op1dbDbm = 23.0; s.MaxPinDbm = 30.0; s.VswrIn = 1.3; s.VswrOut = 1.3;
        Add("lib-pe43711", "pSemi", "9 kHz–6 GHz", "0.25 dB 步进 31.75 dB 高线性中频/射频 DSA", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "att7");
        s.Group = "增益控制"; s.Name = "压控模拟衰减器 VVA"; s.PartNumber = "HMC346AMS8GE";
        s.AttenuatorType = AttenuatorType.Vva; s.VvaCurve = VvaCurveSpec.Hmc346Negative3V();
        s.GainDb = -6.0; s.NfDb = 6.0; s.Oip3Dbm = 30.0; s.Oip2Dbm = 58.0; s.Op1dbDbm = 18.0; s.VswrIn = 1.5; s.VswrOut = 1.5;
        Add("lib-hmc346", "ADI", "0.1–8 GHz", "连续可调 30 dB 压控模拟衰减器 (VVA · 0~-3 V 曲线)", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "att8");
        s.Group = "增益控制"; s.Name = "宽带压控衰减器 VVA"; s.PartNumber = "HMC712ALP3CE";
        s.AttenuatorType = AttenuatorType.Vva; s.VvaCurve = VvaCurveSpec.Hmc712Negative5V();
        s.GainDb = -8.0; s.NfDb = 8.0; s.Oip3Dbm = 32.0; s.Oip2Dbm = 60.0; s.Op1dbDbm = 20.0; s.MaxPinDbm = 30.0; s.VswrIn = 1.55; s.VswrOut = 1.55;
        Add("lib-hmc712", "ADI", "5–26.5 GHz", "宽带连续可调 28 dB 模拟压控衰减器 (VVA · 0~-5 V 曲线)", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "att6");
        s.Group = "级间匹配"; s.Name = "固定 2dB 匹配衰减"; s.PartNumber = "GAT-2+";
        s.AttenuatorType = AttenuatorType.Fixed;
        s.GainDb = -2.0; s.NfDb = 2.0; s.Oip3Dbm = null; s.Oip2Dbm = null; s.Op1dbDbm = null; s.MaxPinDbm = 30.0; s.VswrIn = 1.15; s.VswrOut = 1.15;
        Add("lib-gat2", "Mini-Circuits", "DC–18 GHz", "级间阻抗匹配与驻波改善衰减器", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "att2");
        s.Group = "级间匹配"; s.Name = "固定 3dB 匹配衰减"; s.PartNumber = "GAT-3+";
        s.AttenuatorType = AttenuatorType.Fixed;
        s.GainDb = -3.0; s.NfDb = 3.0; s.Oip3Dbm = null; s.Oip2Dbm = null; s.Op1dbDbm = null; s.MaxPinDbm = 30.0; s.VswrIn = 1.15; s.VswrOut = 1.15;
        Add("lib-gat3", "Mini-Circuits", "DC–18 GHz", "级间阻抗匹配与驻波改善衰减器", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "att3");
        s.Group = "级间匹配"; s.Name = "固定 6dB 匹配衰减"; s.PartNumber = "GAT-6+";
        s.AttenuatorType = AttenuatorType.Fixed;
        s.GainDb = -6.0; s.NfDb = 6.0; s.Oip3Dbm = null; s.Oip2Dbm = null; s.Op1dbDbm = null; s.MaxPinDbm = 30.0; s.VswrIn = 1.15; s.VswrOut = 1.15;
        Add("lib-gat6", "Mini-Circuits", "DC–18 GHz", "级间增益配平与隔离衰减器", s);

        s = Stage.DefaultForKind(StageKind.Equalizer, "eq1");
        s.Group = "幅频校正"; s.Name = "2-18G 正斜率均衡器"; s.PartNumber = "EQY-4-24+"; s.GainDb = -2.5; s.NfDb = 2.5; s.EqualizerSlopeDb = 4.0;
        Add("lib-eqy4", "Mini-Circuits", "DC–20 GHz", "4 dB 正斜率增益平坦补偿", s);

        s = Stage.DefaultForKind(StageKind.Equalizer, "eq2");
        s.Group = "幅频校正"; s.Name = "6dB 宽带均衡器"; s.PartNumber = "EQY-6-24+"; s.GainDb = -3.5; s.NfDb = 3.5; s.EqualizerSlopeDb = 6.0;
        Add("lib-eqy6", "Mini-Circuits", "DC–20 GHz", "6 dB 正斜率宽带幅频均衡", s);

        s = Stage.DefaultForKind(StageKind.Limiter, "lim1");
        s.Group = "射频前端"; s.Name = "PIN 二极管限幅器"; s.PartNumber = "VLM-183+";
        s.GainDb = -0.8; s.NfDb = 0.8; s.Oip3Dbm = 38.0; s.Op1dbDbm = 15.0;
        Add("lib-vlm183", "Mini-Circuits", "2–18 GHz", "接收通道大信号过载限幅保护", s);

        s = Stage.DefaultForKind(StageKind.Limiter, "lim2");
        s.Group = "射频前端"; s.Name = "宽带双级 VPIN 限幅器"; s.PartNumber = "TGL2201-SM";
        s.GainDb = -0.8; s.NfDb = 0.8; s.Oip3Dbm = 40.0; s.Op1dbDbm = 17.5; s.MaxPinDbm = 37.0;
        Add("lib-hmcc019", "Qorvo", "3–25 GHz", "无偏置双级 VPIN 高功率前端限幅保护芯片", s);

        s = Stage.DefaultForKind(StageKind.Cable, "cbl1");
        s.Group = "互连损耗"; s.Name = "半柔同轴电缆"; s.PartNumber = "UT-085-20CM";
        s.GainDb = -1.2; s.NfDb = 1.2; s.VswrIn = 1.2; s.VswrOut = 1.2;
        Add("lib-ut085", "Generic", "DC–20 GHz", "50 Ω 低损半柔同轴互连组件", s);

        s = Stage.DefaultForKind(StageKind.Cable, "cbl2");
        s.Group = "互连损耗"; s.Name = "高频微带传输线"; s.PartNumber = "RO4350B-50";
        s.GainDb = -0.6; s.NfDb = 0.6; s.VswrIn = 1.15; s.VswrOut = 1.15;
        Add("lib-ro4350", "Rogers", "DC–20 GHz", "板级 50 Ω 低损耗微带互连线", s);

        s = Stage.DefaultForKind(StageKind.Filter, "flt1");
        s.Group = "射频前端"; s.Name = "子带预选滤波器"; s.PartNumber = "BPF-6-12G";
        s.FilterType = FilterType.BandPass;
        s.GainDb = -2.2; s.NfDb = 2.2; s.VswrIn = 1.6; s.VswrOut = 1.6;
        s.FilterPassbandStartMhz = 6000.0; s.FilterPassbandStopMhz = 12000.0; s.FilterRejectionDb = 50.0;
        Add("lib-bpf612", "Custom", "6–12 GHz", "开关预选滤波器组典型插损", s, "端口预留 0402 π 型微调焊盘");

        s = Stage.DefaultForKind(StageKind.Filter, "flt2");
        s.Group = "中频通道"; s.Name = "中频声表/LC带通"; s.PartNumber = "IF-BPF-1200M";
        s.FilterType = FilterType.BandPass;
        s.GainDb = -2.0; s.NfDb = 2.0; s.VswrIn = 1.4; s.VswrOut = 1.4;
        s.FilterPassbandStartMhz = 950.0; s.FilterPassbandStopMhz = 1450.0; s.FilterRejectionDb = 55.0;
        Add("lib-if1200", "Custom", "950–1450 MHz", "中频抗混叠与杂散抑制滤波", s);

        s = Stage.DefaultForKind(StageKind.Filter, "flt3");
        s.Group = "中频通道"; s.Name = "低通滤波器 LPF"; s.PartNumber = "LFCN-600+";
        s.FilterType = FilterType.LowPass;
        s.GainDb = -1.2; s.NfDb = 1.2; s.VswrIn = 1.3; s.VswrOut = 1.3;
        s.FilterPassbandStopMhz = 600.0; s.FilterRejectionDb = 45.0;
        Add("lib-lpf600", "Mini-Circuits", "DC–600 MHz", "LTCC 贴片低通滤波器", s);

        s = Stage.DefaultForKind(StageKind.Filter, "flt4");
        s.Group = "射频前端"; s.Name = "高通滤波器 HPF"; s.PartNumber = "HFCN-2000+";
        s.FilterType = FilterType.HighPass;
        s.GainDb = -1.5; s.NfDb = 1.5; s.VswrIn = 1.4; s.VswrOut = 1.4;
        s.FilterPassbandStartMhz = 2260.0; s.FilterRejectionDb = 40.0;
        Add("lib-hpf2000", "Mini-Circuits", "2.26–6.25 GHz", "LTCC 射频高通滤波器", s);

        s = Stage.DefaultForKind(StageKind.Filter, "flt5");
        s.Group = "射频前端"; s.Name = "带阻/陷波器 BSF"; s.PartNumber = "BSF-LO-NOTCH";
        s.FilterType = FilterType.BandStop;
        s.GainDb = -1.8; s.NfDb = 1.8; s.VswrIn = 1.45; s.VswrOut = 1.45;
        s.FilterPassbandStartMhz = 11000.0; s.FilterPassbandStopMhz = 11400.0; s.FilterRejectionDb = 45.0;
        Add("lib-bsfnotch", "Custom", "2–18 GHz", "本振/强干扰窄带陷波器", s);

        // =========================================================================
        // Verified Real Datasheet Parts — TI (Texas Instruments)
        // =========================================================================
        s = Stage.DefaultForKind(StageKind.Amplifier, "ti1");
        s.Group = "射频放大"; s.Name = "宽带射频增益模块"; s.PartNumber = "TRF37D73";
        s.GainDb = 19.5; s.NfDb = 3.25; s.Oip3Dbm = 28.0; s.Op1dbDbm = 16.5; s.MaxPinDbm = 10.0; s.VswrIn = 1.4; s.VswrOut = 1.4;
        s.DcVoltageV = 3.3; s.DcCurrentMa = 53.0;
        Add("lib-ti-trf37d73", "TI", "0.001–6 GHz", "3.3V 低功耗 1–6000 MHz 宽带增益模块", s, "片内 50 Ω 匹配，外接偏置电感与隔直电容");

        s = Stage.DefaultForKind(StageKind.Amplifier, "ti2");
        s.Group = "射频放大"; s.Name = "宽带通用增益模块"; s.PartNumber = "TRF37A73";
        s.GainDb = 12.0; s.NfDb = 4.5; s.Oip3Dbm = 28.5; s.Op1dbDbm = 14.5; s.MaxPinDbm = 12.0; s.VswrIn = 1.4; s.VswrOut = 1.4;
        s.DcVoltageV = 3.3; s.DcCurrentMa = 55.0;
        Add("lib-ti-trf37a73", "TI", "0.001–6 GHz", "1–6000 MHz 12 dB 通用增益级", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "ti3");
        s.Group = "中频/射频驱动"; s.Name = "高线性射频增益模块"; s.PartNumber = "TRF37A75";
        s.GainDb = 12.0; s.NfDb = 4.0; s.Oip3Dbm = 32.5; s.Op1dbDbm = 18.0; s.MaxPinDbm = 15.0; s.VswrIn = 1.35; s.VswrOut = 1.35;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 80.0;
        Add("lib-ti-trf37a75", "TI", "0.04–6 GHz", "高 OIP3 5V 驱动/缓冲增益模块", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "ti4");
        s.Group = "射频放大"; s.Name = "11G 超宽带射频放大"; s.PartNumber = "TRF1208";
        s.GainDb = 16.0; s.NfDb = 7.0; s.Oip3Dbm = 32.0; s.Op1dbDbm = 15.0; s.MaxPinDbm = 12.0; s.VswrIn = 1.5; s.VswrOut = 1.5;
        s.DcVoltageV = 3.3; s.DcCurrentMa = 138.0;
        Add("lib-ti-trf1208", "TI", "0.01–11 GHz", "单端转差分超宽带射频放大器", s);

        // =========================================================================
        // Verified Real Datasheet Parts — ADI (Analog Devices) Extended
        // =========================================================================
        s = Stage.DefaultForKind(StageKind.Amplifier, "adi1");
        s.Group = "射频前端"; s.Name = "超低噪 GaAs LNA"; s.PartNumber = "HMC8410";
        s.GainDb = 19.5; s.NfDb = 1.1; s.Oip3Dbm = 33.0; s.Oip2Dbm = 51.0; s.Op1dbDbm = 21.5; s.MaxPinDbm = 15.0; s.VswrIn = 1.45; s.VswrOut = 1.4;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 65.0;
        Add("lib-adi-hmc8410", "ADI", "0.01–10 GHz", "1.1 dB 超低噪声高线性 pHEMT LNA", s, "片内 50 Ω 匹配，单电源 5V 供电");

        s = Stage.DefaultForKind(StageKind.Amplifier, "adi2");
        s.Group = "中频通道"; s.Name = "高增益射频/中频放大"; s.PartNumber = "ADL5545";
        s.GainDb = 24.1; s.NfDb = 2.9; s.Oip3Dbm = 36.4; s.Oip2Dbm = 54.4; s.Op1dbDbm = 18.1; s.MaxPinDbm = 10.0; s.VswrIn = 1.4; s.VswrOut = 1.4;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 56.0;
        Add("lib-adi-adl5545", "ADI", "0.03–6 GHz", "24 dB 高增益低功耗 InGaP 增益模块", s);

        s = Stage.DefaultForKind(StageKind.Mixer, "adi3");
        s.Group = "毫米波变频"; s.Name = "毫米波宽带 I/Q 混频"; s.PartNumber = "HMC8192";
        s.GainDb = -9.5; s.NfDb = 12.0; s.Oip3Dbm = 14.5; s.Op1dbDbm = 7.5; s.MaxPinDbm = 20.0; s.VswrIn = 1.8; s.VswrOut = 1.8;
        s.Mixer = new MixerSpec { LoFreqMhz = 26000.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 15.0 };
        Add("lib-adi-hmc8192", "ADI", "20–42 GHz", "20–42 GHz 无源镜像抑制 / I/Q 混频器", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "adi4");
        s.Group = "增益控制"; s.Name = "6位 0.25dB 高线性 DSA"; s.PartNumber = "HMC792A";
        s.AttenuatorType = AttenuatorType.Dsa; s.AttenStepDb = 0.25;
        s.GainDb = -1.8; s.NfDb = 1.8; s.Oip3Dbm = 51.2; s.Oip2Dbm = 77.2; s.Op1dbDbm = 26.2; s.MaxPinDbm = 30.0; s.VswrIn = 1.3; s.VswrOut = 1.3;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 1.0;
        Add("lib-adi-hmc792a", "ADI", "DC–6 GHz", "0.25 dB 步进 15.75 dB IIP3 +53 dBm 高线性 DSA", s);

        s = Stage.DefaultForKind(StageKind.Switch, "adi5");
        s.Group = "输入切换"; s.Name = "高隔离宽带 SPDT 开关"; s.PartNumber = "HMC1118";
        s.SwitchType = SwitchType.Spdt;
        s.GainDb = -0.7; s.NfDb = 0.7; s.Oip3Dbm = 61.3; s.Oip2Dbm = 85.3; s.Op1dbDbm = 34.3; s.MaxPinDbm = 37.0; s.VswrIn = 1.3; s.VswrOut = 1.3;
        Add("lib-adi-hmc1118", "ADI", "0.00001–13 GHz", "0.7 dB 超低插损高功率非反射 SPDT", s);

        // =========================================================================
        // Verified Real Datasheet Parts — Mini-Circuits Extended
        // =========================================================================
        s = Stage.DefaultForKind(StageKind.Amplifier, "mcl1");
        s.Group = "射频前端"; s.Name = "超低噪宽带 LNA"; s.PartNumber = "PMA3-83LN+";
        s.GainDb = 21.0; s.NfDb = 1.3; s.Oip3Dbm = 35.0; s.Oip2Dbm = 53.0; s.Op1dbDbm = 20.7; s.MaxPinDbm = 15.0; s.VswrIn = 1.45; s.VswrOut = 1.4;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 62.0;
        Add("lib-mcl-pma383ln", "Mini-Circuits", "0.5–8 GHz", "1.3 dB NF / +35 dBm OIP3 E-pHEMT 低噪放", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "mcl2");
        s.Group = "中频/射频驱动"; s.Name = "宽带 InGaP 增益模块"; s.PartNumber = "GVA-84+";
        s.GainDb = 17.4; s.NfDb = 5.5; s.Oip3Dbm = 34.0; s.Oip2Dbm = 52.0; s.Op1dbDbm = 20.5; s.MaxPinDbm = 13.0; s.VswrIn = 1.4; s.VswrOut = 1.4;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 105.0;
        Add("lib-mcl-gva84", "Mini-Circuits", "DC–7 GHz", "高动态 DC–7 GHz InGaP HBT 驱动放大器", s);

        s = Stage.DefaultForKind(StageKind.Mixer, "mcl3");
        s.Group = "下变频段"; s.Name = "宽带双平衡混频器"; s.PartNumber = "SIM-153LH+";
        s.GainDb = -7.5; s.NfDb = 8.0; s.Oip3Dbm = 10.5; s.Op1dbDbm = 1.5; s.MaxPinDbm = 10.0; s.VswrIn = 1.8; s.VswrOut = 1.8;
        s.Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 10.0 };
        Add("lib-mcl-sim153lh", "Mini-Circuits", "3.2–15 GHz", "Level 10 宽带贴片双平衡混频器", s);

        s = Stage.DefaultForKind(StageKind.Mixer, "mcl4");
        s.Group = "下变频段"; s.Name = "LTCC 双平衡混频器"; s.PartNumber = "MCA1-12G+";
        s.GainDb = -6.2; s.NfDb = 6.8; s.Oip3Dbm = 13.8; s.Op1dbDbm = 4.5; s.MaxPinDbm = 13.0; s.VswrIn = 1.7; s.VswrOut = 1.7;
        s.Mixer = new MixerSpec { LoFreqMhz = 9200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 7.0, SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level7DoubleBalanced) };
        Add("lib-mcl-mca112g", "Mini-Circuits", "3.8–12 GHz", "低变频损耗 Level 7 LTCC 双平衡混频器", s);

        // =========================================================================
        // Verified Real Datasheet Parts — Marki Microwave Extended
        // =========================================================================
        s = Stage.DefaultForKind(StageKind.Mixer, "mk1");
        s.Group = "下变频段"; s.Name = "2-18G 经典双平衡混频"; s.PartNumber = "M1-0218";
        s.GainDb = -7.5; s.NfDb = 8.0; s.Oip3Dbm = 5.5; s.Op1dbDbm = 1.5; s.MaxPinDbm = 13.0; s.VswrIn = 1.8; s.VswrOut = 1.8;
        s.Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 13.0 };
        Add("lib-marki-m10218", "Marki", "2–18 GHz", "2–18 GHz 高隔离低损耗双平衡混频器", s);

        s = Stage.DefaultForKind(StageKind.Mixer, "mk2");
        s.Group = "下变频段"; s.Name = "高线性宽带双平衡混频"; s.PartNumber = "MM1-0420H";
        s.GainDb = -7.0; s.NfDb = 7.5; s.Oip3Dbm = 14.0; s.Op1dbDbm = 7.0; s.MaxPinDbm = 17.0; s.VswrIn = 1.8; s.VswrOut = 1.8;
        s.Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 17.0, SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level17TripleBalanced) };
        Add("lib-marki-mm10420h", "Marki", "4–20 GHz", "Level 17 高阻挡高 IIP3 宽带 MMIC 混频器", s);

        s = Stage.DefaultForKind(StageKind.Mixer, "mk3");
        s.Group = "二次变频"; s.Name = "超高线性三平衡混频"; s.PartNumber = "T3-03";
        s.GainDb = -7.0; s.NfDb = 7.5; s.Oip3Dbm = 24.0; s.Oip2Dbm = 50.0; s.Op1dbDbm = 13.0; s.MaxPinDbm = 23.0; s.VswrIn = 1.6; s.VswrOut = 1.6;
        s.Mixer = new MixerSpec { LoFreqMhz = 1800.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 18.0, SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level17TripleBalanced) };
        Add("lib-marki-t303", "Marki", "0.01–3 GHz", "IIP3 > +30 dBm 超低杂散三平衡混频器", s);

        s = Stage.DefaultForKind(StageKind.Splitter, "mk4");
        s.Group = "功分网络"; s.Name = "2-18G 二功分器"; s.PartNumber = "PD-0218";
        s.SplitterType = SplitterType.Way2;
        s.GainDb = -4.0; s.NfDb = 4.0; s.VswrIn = 1.45; s.VswrOut = 1.45;
        Add("lib-marki-pd0218", "Marki", "2–18 GHz", "超宽带高隔离 2-18 GHz Wilkinson 二功分", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "mk5");
        s.Group = "本振/射频驱动"; s.Name = "26.5G 分布式宽带放大"; s.PartNumber = "ADM-0026";
        s.GainDb = 12.5; s.NfDb = 4.5; s.Oip3Dbm = 25.5; s.Op1dbDbm = 18.5; s.MaxPinDbm = 15.0; s.VswrIn = 1.6; s.VswrOut = 1.6;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 150.0;
        Add("lib-marki-adm0026", "Marki", "0.005–26.5 GHz", "5 MHz–26.5 GHz 超宽带射频/本振驱动放大器", s);

        // =========================================================================
        // Verified Real Datasheet Parts — 合肥芯谷微电子 (IC Valley)
        // =========================================================================
        s = Stage.DefaultForKind(StageKind.Amplifier, "xgw1");
        s.Group = "末级功放"; s.Name = "C波段 GaAs 功率放大"; s.PartNumber = "IPA-0607H";
        s.GainDb = 20.0; s.NfDb = 5.5; s.Oip3Dbm = 42.5; s.Oip2Dbm = 60.5; s.Op1dbDbm = 31.0; s.MaxPinDbm = 18.0; s.VswrIn = 1.6; s.VswrOut = 1.6;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 650.0;
        Add("lib-xgw-ipa0607h", "芯谷微电子", "6.25–7.25 GHz", "国产 C 波段 1W+ GaAs 功率放大器", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "xgw2");
        s.Group = "末级功放"; s.Name = "5-7G 高功率 GaAs PA"; s.PartNumber = "IPA-0507B";
        s.GainDb = 21.5; s.NfDb = 5.5; s.Oip3Dbm = 45.0; s.Oip2Dbm = 63.0; s.Op1dbDbm = 36.0; s.MaxPinDbm = 20.0; s.VswrIn = 1.6; s.VswrOut = 1.6;
        s.DcVoltageV = 8.0; s.DcCurrentMa = 1000.0;
        Add("lib-xgw-ipa0507b", "芯谷微电子", "5–7 GHz", "国产 5–7 GHz 4W 高效率 GaAs 功率放大器", s);

        // =========================================================================
        // Verified Real Datasheet Parts — 北京中电宏业 (CEMAX)
        // =========================================================================
        s = Stage.DefaultForKind(StageKind.Amplifier, "zdhy1");
        s.Group = "射频前端"; s.Name = "超宽带极低噪 LNA"; s.PartNumber = "ZDH9160";
        s.GainDb = 21.5; s.NfDb = 0.8; s.Oip3Dbm = 32.0; s.Oip2Dbm = 50.0; s.Op1dbDbm = 19.0; s.MaxPinDbm = 15.0; s.VswrIn = 1.5; s.VswrOut = 1.45;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 65.0;
        Add("lib-zdhy-zdh9160", "中电宏业", "0.03–8 GHz", "国产 0.8 dB 极低噪宽带 LNA (QFN 3×3)", s);

        s = Stage.DefaultForKind(StageKind.Amplifier, "zdhy2");
        s.Group = "射频前端"; s.Name = "宽带低噪放 LNA"; s.PartNumber = "ZDH9060";
        s.GainDb = 21.0; s.NfDb = 0.8; s.Oip3Dbm = 31.0; s.Oip2Dbm = 49.0; s.Op1dbDbm = 18.5; s.MaxPinDbm = 15.0; s.VswrIn = 1.5; s.VswrOut = 1.45;
        s.DcVoltageV = 5.0; s.DcCurrentMa = 60.0;
        Add("lib-zdhy-zdh9060", "中电宏业", "0.03–8 GHz", "国产 30 MHz–8 GHz 宽带低噪声放大器 (QFN 3×3)", s);

        s = Stage.DefaultForKind(StageKind.Switch, "zdhy3");
        s.Group = "通道通断"; s.Name = "低插损 SPST 开关"; s.PartNumber = "ZDH5055";
        s.SwitchType = SwitchType.Spst;
        s.GainDb = -0.4; s.NfDb = 0.4; s.Oip3Dbm = 52.0; s.Oip2Dbm = 76.0; s.Op1dbDbm = 28.6; s.MaxPinDbm = 30.0; s.VswrIn = 1.25; s.VswrOut = 1.25;
        Add("lib-zdhy-zdh5055", "中电宏业", "DC–6 GHz", "国产 0.4 dB 低插损单刀单掷开关", s);

        s = Stage.DefaultForKind(StageKind.Switch, "zdhy4");
        s.Group = "输入切换"; s.Name = "低插损 SPDT 开关"; s.PartNumber = "ZDH5195";
        s.SwitchType = SwitchType.Spdt;
        s.GainDb = -0.6; s.NfDb = 0.6; s.Oip3Dbm = 52.0; s.Oip2Dbm = 76.0; s.Op1dbDbm = 28.4; s.MaxPinDbm = 30.0; s.VswrIn = 1.25; s.VswrOut = 1.25;
        Add("lib-zdhy-zdh5195", "中电宏业", "DC–6 GHz", "国产 0.6 dB 低插损单刀双掷开关", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "zdhy5");
        s.Group = "增益控制"; s.Name = "20G 宽带 6位 DSA"; s.PartNumber = "ZDE2220";
        s.AttenuatorType = AttenuatorType.Dsa; s.AttenStepDb = 0.5;
        s.GainDb = -4.5; s.NfDb = 4.5; s.Oip3Dbm = 45.0; s.Oip2Dbm = 71.0; s.Op1dbDbm = 21.5; s.MaxPinDbm = 27.0; s.VswrIn = 1.5; s.VswrOut = 1.5;
        s.DcVoltageV = 3.3; s.DcCurrentMa = 5.0;
        Add("lib-zdhy-zde2220", "中电宏业", "DC–20 GHz", "国产 DC–20 GHz 0.5 dB 步进 6位宽带数控衰减器", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "zdhy6");
        s.Group = "增益控制"; s.Name = "8G 7位 0.25dB DSA"; s.PartNumber = "ZDH2608";
        s.AttenuatorType = AttenuatorType.Dsa; s.AttenStepDb = 0.25;
        s.GainDb = -2.5; s.NfDb = 2.5; s.Oip3Dbm = 48.0; s.Oip2Dbm = 74.0; s.Op1dbDbm = 23.5; s.MaxPinDbm = 27.0; s.VswrIn = 1.35; s.VswrOut = 1.35;
        s.DcVoltageV = 3.3; s.DcCurrentMa = 5.0;
        Add("lib-zdhy-zdh2608", "中电宏业", "0.00001–8 GHz", "国产 9 kHz–8 GHz 0.25 dB 步进 7位数控衰减器", s);

        s = Stage.DefaultForKind(StageKind.Attenuator, "zdhy7");
        s.Group = "增益控制"; s.Name = "6G 6位 0.5dB DSA"; s.PartNumber = "ZDH2808";
        s.AttenuatorType = AttenuatorType.Dsa; s.AttenStepDb = 0.5;
        s.GainDb = -2.3; s.NfDb = 2.3; s.Oip3Dbm = 48.0; s.Oip2Dbm = 74.0; s.Op1dbDbm = 23.7; s.MaxPinDbm = 27.0; s.VswrIn = 1.35; s.VswrOut = 1.35;
        s.DcVoltageV = 3.3; s.DcCurrentMa = 5.0;
        Add("lib-zdhy-zdh2808", "中电宏业", "DC–6 GHz", "国产 DC–6 GHz 0.5 dB 步进 6位数控衰减器", s);

        s = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb1");
        s.Group = "射频前端"; s.Name = "2-18G 4通道开关滤波组"; s.PartNumber = "SFB-4CH-18G";
        s.GainDb = -4.5; s.NfDb = 4.5; s.Oip3Dbm = 45.0; s.Oip2Dbm = 70.0; s.Op1dbDbm = 24.5; s.VswrIn = 1.6; s.VswrOut = 1.6;
        s.FilterBank = FilterBankSpec.DefaultBroadband4Band();
        Add("lib-sfb4ch", "Custom", "2–18 GHz", "四通道预选开关滤波器组（2-4 / 4-8 / 8-12 / 12-18 GHz）", s);

        s = Stage.DefaultForKind(StageKind.SwitchFilterBank, "sfb2");
        s.Group = "射频前端"; s.Name = "2-18G 6通道开关滤波组"; s.PartNumber = "SFB-6CH-18G";
        s.GainDb = -4.6; s.NfDb = 4.6; s.Oip3Dbm = 45.0; s.Oip2Dbm = 70.0; s.Op1dbDbm = 24.4; s.VswrIn = 1.6; s.VswrOut = 1.6;
        s.FilterBank = FilterBankSpec.DefaultBroadband6Band();
        Add("lib-sfb6ch", "Custom", "2–18 GHz", "六通道窄分频预选开关滤波器组（更高带外抑制）", s);

        AppendExtendedVerifiedCatalog(Add);
        return lib;
    }

    private static bool TryMigrateLegacyBuiltinSeed(LibraryEntry cur, LibraryEntry b, out LibraryEntry migrated, out bool isCustomizedLegacy)
    {
        migrated = cur;
        isCustomizedLegacy = false;
        static bool Near(double a, double x) => Math.Abs(a - x) <= 1e-9;
        static bool NearOpt(double? a, double? x) => a.HasValue == x.HasValue && (!a.HasValue || Math.Abs(a.Value - x!.Value) <= 1e-9);
        static bool EqStr(string? a, string? x) => string.Equals(a ?? "", x ?? "", StringComparison.Ordinal);

        bool hasCustomAssets = (cur.Assets != null && cur.Assets.Any(a =>
            a != null && !(cur.Id == "lib-cmd297"
              && a.Kind == LibraryAssetKind.S2p
              && a.RelativePath != null
              && string.Equals(Path.GetFileName(a.RelativePath), "LNA_2_18GHz_sample.s2p", StringComparison.OrdinalIgnoreCase)
              && string.Equals(a.Label, "25°C 标称实测", StringComparison.Ordinal))))
            || !string.IsNullOrWhiteSpace(cur.Stage.S2pPath)
            || !string.IsNullOrWhiteSpace(cur.Stage.S2pEmbeddedText);

        var legacy = TryBuildLegacySeedForId(cur.Id);
        if (legacy == null) return false;

        // Compare EVERY user-editable metadata & RF specification field against the exact historical seed.
        // If the user customized ANY spec, tolerance, cost, DC bias, note, matching note, or custom spur override, preserve it
        // AND flag isCustomizedLegacy so generic backfills cannot overwrite user-cleared fields (e.g., UnitCost = 0).
        if (!MatchesExactLegacyEntry(cur, legacy, Near, NearOpt, EqStr))
        {
            // Distinguish an already-migrated current seed from a customized legacy row
            isCustomizedLegacy = !MatchesExactLegacyEntry(cur, b, Near, NearOpt, EqStr);
            return false;
        }

        bool isPartReplacement = cur.Id is "lib-cmd297" or "lib-qpa2212" or "lib-hmcc019" or "lib-adrf5019" or "lib-adrf5060";
        if (isPartReplacement)
        {
            if (hasCustomAssets)
            {
                isCustomizedLegacy = true;
                return false;
            }
            cur.Vendor = b.Vendor;
            cur.FreqRange = b.FreqRange;
            cur.FreqMinMhz = b.FreqMinMhz;
            cur.FreqMaxMhz = b.FreqMaxMhz;
            cur.Notes = b.Notes;
            cur.MatchingNotes = b.MatchingNotes;
            cur.Stage = b.Stage.Clone();
            cur.EnsureParsedFreqBounds();
            return true;
        }

        // Exact-match datasheet metadata & mixer LO-drive corrections for untouched legacy rows
        if (cur.Id is "lib-tga2590" or "lib-ep2k" or "lib-ep4ka")
        {
            cur.FreqRange = b.FreqRange;
            cur.FreqMinMhz = b.FreqMinMhz;
            cur.FreqMaxMhz = b.FreqMaxMhz;
            if (cur.Id == "lib-tga2590") cur.Notes = b.Notes;
            cur.EnsureParsedFreqBounds();
            return true;
        }
        if (cur.Id == "lib-hpf2000")
        {
            cur.FreqRange = b.FreqRange;
            cur.FreqMinMhz = b.FreqMinMhz;
            cur.FreqMaxMhz = b.FreqMaxMhz;
            cur.Stage.FilterPassbandStartMhz = b.Stage.FilterPassbandStartMhz;
            cur.EnsureParsedFreqBounds();
            return true;
        }
        if (cur.Id is "lib-ltc5548" or "lib-adi-ltc5552" && cur.Stage.Mixer is { } curMx && b.Stage.Mixer is { } bMx)
        {
            curMx.LoDriveDbm = bMx.LoDriveDbm;
            if (bMx.SpurTable != null) curMx.SpurTable = bMx.SpurTable.Clone();
            cur.Stage.MaxPinDbm = b.Stage.MaxPinDbm;
            if (cur.Id == "lib-ltc5548") cur.Stage.Name = b.Stage.Name;
            cur.Notes = b.Notes;
            return true;
        }
        return false;
    }

    private static bool MatchesExactLegacyEntry(
        LibraryEntry cur,
        LibraryEntry leg,
        Func<double, double, bool> near,
        Func<double?, double?, bool> nearOpt,
        Func<string?, string?, bool> eqStr)
    {
        var cs = cur.Stage;
        var ls = leg.Stage;
        if (cs == null || ls == null) return false;
        if (!eqStr(cur.Vendor, leg.Vendor)
            || !eqStr(cur.FreqRange, leg.FreqRange)
            || !eqStr(cur.Notes, leg.Notes)
            || !eqStr(cur.MatchingNotes, leg.MatchingNotes)
            || cs.Kind != ls.Kind
            || !eqStr(cs.Group, ls.Group)
            || !eqStr(cs.Name, ls.Name)
            || !eqStr(cs.PartNumber, ls.PartNumber)
            || !near(cs.GainDb, ls.GainDb)
            || !near(cs.NfDb, ls.NfDb)
            || !nearOpt(cs.Oip3Dbm, ls.Oip3Dbm)
            || !nearOpt(cs.Oip2Dbm, ls.Oip2Dbm)
            || !nearOpt(cs.Op1dbDbm, ls.Op1dbDbm)
            || !nearOpt(cs.MaxPinDbm, ls.MaxPinDbm)
            || !near(cs.VswrIn, ls.VswrIn)
            || !near(cs.VswrOut, ls.VswrOut)
            || !near(cs.DcVoltageV, ls.DcVoltageV)
            || !near(cs.DcCurrentMa, ls.DcCurrentMa)
            || !near(cs.UnitCost, ls.UnitCost)
            || !near(cs.GainTolDb, ls.GainTolDb)
            || !near(cs.NfTolDb, ls.NfTolDb)
            || !near(cs.Oip3TolDb, ls.Oip3TolDb)
            || cs.SwitchType != ls.SwitchType
            || cs.SplitterType != ls.SplitterType
            || cs.AttenuatorType != ls.AttenuatorType
            || cs.FilterType != ls.FilterType
            || !nearOpt(cs.FilterPassbandStartMhz, ls.FilterPassbandStartMhz)
            || !nearOpt(cs.FilterPassbandStopMhz, ls.FilterPassbandStopMhz)
            || !nearOpt(cs.FilterRejectionDb, ls.FilterRejectionDb)
            || !eqStr(cs.S2pPath, ls.S2pPath)
            || !eqStr(cs.S2pEmbeddedText, ls.S2pEmbeddedText))
            return false;

        if (ls.Mixer != null)
        {
            if (cs.Mixer == null) return false;
            var cm = cs.Mixer;
            var lm = ls.Mixer;
            if (!near(cm.LoFreqMhz, lm.LoFreqMhz)
                || cm.Mode != lm.Mode
                || cm.NfMode != lm.NfMode
                || !near(cm.LoDriveDbm, lm.LoDriveDbm)
                || cm.AutoTrackLo != lm.AutoTrackLo
                || !near(cm.TargetIfMhz, lm.TargetIfMhz))
                return false;
            // Accept historical null SpurTable (commit 12135da lib-ltc5548) when comparing against a legacy seed without SpurTable,
            // or require exact match on ALL persisted SpurTable fields (Preset, BasePreset, RefRfPinDbm, RefLoDriveDbm, CustomOverrides).
            if (cm.SpurTable != null)
            {
                var expectedTable = lm.SpurTable ?? MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced);
                if (cm.SpurTable.Preset != expectedTable.Preset
                    || cm.SpurTable.BasePreset != expectedTable.BasePreset
                    || !near(cm.SpurTable.RefRfPinDbm, expectedTable.RefRfPinDbm)
                    || !near(cm.SpurTable.RefLoDriveDbm, expectedTable.RefLoDriveDbm)
                    || (cm.SpurTable.CustomOverrides != null && cm.SpurTable.CustomOverrides.Count > 0))
                    return false;
            }
            else if (lm.SpurTable != null)
            {
                return false;
            }
        }
        return true;
    }

    private static LibraryEntry? TryBuildLegacySeedForId(string id)
    {
        static LibraryEntry Mk(string entryId, string vendor, string freq, string notes, Stage st, string matching = "")
        {
            st.Id = entryId;
            st.Vendor = vendor;
            return new LibraryEntry { Id = entryId, Vendor = vendor, FreqRange = freq, Notes = notes, MatchingNotes = matching, Stage = st };
        }

        switch (id)
        {
            case "lib-cmd297":
            {
                var s = Stage.DefaultForKind(StageKind.Amplifier, id);
                s.Group = "前置放大"; s.Name = "超宽带低噪放"; s.PartNumber = "CMD297P34";
                s.GainDb = 21.0; s.NfDb = 1.8; s.Oip3Dbm = 29.0; s.Oip2Dbm = 48.0; s.Op1dbDbm = 17.0; s.MaxPinDbm = 12.0; s.VswrIn = 1.6; s.VswrOut = 1.5;
                s.DcVoltageV = 3.0; s.DcCurrentMa = 45.0; s.UnitCost = 390;
                return Mk(id, "Qorvo", "2–18 GHz", "宽带低噪声放大器", s, "宽带内匹配 50 Ω，输入端口 0201 隔直电容");
            }
            case "lib-qpa2212":
            {
                var s = Stage.DefaultForKind(StageKind.Amplifier, id);
                s.Group = "末级功放"; s.Name = "GaN 宽带功放 PA"; s.PartNumber = "QPA2212";
                s.GainDb = 24.0; s.NfDb = 5.5; s.Oip3Dbm = 42.0; s.Oip2Dbm = 62.0; s.Op1dbDbm = 34.0; s.MaxPinDbm = 20.0; s.VswrIn = 1.6; s.VswrOut = 1.6;
                s.DcVoltageV = 28.0; s.DcCurrentMa = 320.0; s.UnitCost = 1850;
                return Mk(id, "Qorvo", "2–18 GHz", "宽带 GaN 末级发射功放", s);
            }
            case "lib-hmcc019":
            {
                var s = Stage.DefaultForKind(StageKind.Limiter, id);
                s.Group = "射频前端"; s.Name = "宽带高耐受限幅器"; s.PartNumber = "HMC-C019";
                s.GainDb = -1.2; s.NfDb = 1.2; s.Oip3Dbm = 40.0; s.Op1dbDbm = 17.0; s.MaxPinDbm = 36.0;
                return Mk(id, "ADI", "2–20 GHz", "高功率承受前端限幅保护模块", s);
            }
            case "lib-adrf5019":
            {
                var s = Stage.DefaultForKind(StageKind.Switch, id);
                s.Group = "通道通断"; s.Name = "宽带 SPST 开关"; s.PartNumber = "ADRF5019";
                s.SwitchType = SwitchType.Spst;
                s.GainDb = -1.2; s.NfDb = 1.2; s.Oip3Dbm = 52.0; s.Oip2Dbm = 76.0; s.Op1dbDbm = 27.5; s.MaxPinDbm = 30.0;
                return Mk(id, "ADI", "0.1–20 GHz", "高隔离单刀单掷开关", s);
            }
            case "lib-adrf5060":
            {
                var s = Stage.DefaultForKind(StageKind.Switch, id);
                s.Group = "开关矩阵"; s.Name = "宽带 SP6T 开关"; s.PartNumber = "ADRF5060";
                s.SwitchType = SwitchType.Sp6t;
                s.GainDb = -3.0; s.NfDb = 3.0; s.Oip3Dbm = 46.0; s.Oip2Dbm = 70.0; s.Op1dbDbm = 25.0; s.MaxPinDbm = 29.0;
                return Mk(id, "ADI", "0.1–20 GHz", "六选一多路切换开关", s);
            }
            case "lib-tga2590":
            {
                var s = Stage.DefaultForKind(StageKind.Amplifier, id);
                s.Group = "输出驱动"; s.Name = "高线性宽带驱动"; s.PartNumber = "TGA2590";
                s.GainDb = 22.0; s.NfDb = 4.2; s.Oip3Dbm = 37.0; s.Oip2Dbm = 54.0; s.Op1dbDbm = 26.0; s.MaxPinDbm = 20.0;
                s.DcVoltageV = 20.0; s.DcCurrentMa = 200.0; s.UnitCost = 1280;
                return Mk(id, "Qorvo", "6–18 GHz", "高 P1dB 功率驱动", s);
            }
            case "lib-ep2k":
            {
                var s = Stage.DefaultForKind(StageKind.Splitter, id);
                s.Group = "开关矩阵"; s.Name = "1分2 宽带功分器"; s.PartNumber = "EP2K+";
                s.SplitterType = SplitterType.Way2;
                s.GainDb = -3.8; s.NfDb = 3.8;
                return Mk(id, "Mini-Circuits", "2–18 GHz", "MMIC 宽带二功分", s);
            }
            case "lib-ep4ka":
            {
                var s = Stage.DefaultForKind(StageKind.Splitter, id);
                s.Group = "开关矩阵"; s.Name = "1分4 宽带功分网络"; s.PartNumber = "EP4KA+";
                s.SplitterType = SplitterType.Way4;
                s.GainDb = -7.2; s.NfDb = 7.2;
                return Mk(id, "Mini-Circuits", "2–18 GHz", "MMIC 宽带四功分", s);
            }
            case "lib-hpf2000":
            {
                var s = Stage.DefaultForKind(StageKind.Filter, id);
                s.Group = "射频前端"; s.Name = "高通滤波器 HPF"; s.PartNumber = "HFCN-2000+";
                s.FilterType = FilterType.HighPass;
                s.GainDb = -1.5; s.NfDb = 1.5; s.VswrIn = 1.4; s.VswrOut = 1.4;
                s.FilterPassbandStartMhz = 2000.0; s.FilterRejectionDb = 40.0;
                return Mk(id, "Mini-Circuits", "2–18 GHz", "LTCC 射频高通滤波器", s);
            }
            case "lib-ltc5548":
            {
                var s = Stage.DefaultForKind(StageKind.Mixer, id);
                s.Group = "下变频段"; s.Name = "宽带 I/Q 混频器"; s.PartNumber = "LTC5548";
                s.GainDb = -7.5; s.NfDb = 8.0; s.Oip3Dbm = 17.0; s.Oip2Dbm = 44.0; s.Op1dbDbm = 8.5; s.MaxPinDbm = 20.0;
                s.Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 13.0, SpurTable = null! };
                return Mk(id, "ADI", "2–14 GHz", "集成倍频 LO 缓冲混频器", s);
            }
            case "lib-adi-ltc5552":
            {
                var s = Stage.DefaultForKind(StageKind.Mixer, id);
                s.Group = "下变频段"; s.Name = "3-20G 宽带混频器"; s.PartNumber = "LTC5552";
                s.GainDb = -8.0; s.NfDb = 11.7; s.Oip3Dbm = 10.0; s.Oip2Dbm = 36.0; s.Op1dbDbm = 4.0; s.MaxPinDbm = 21.0; s.VswrIn = 1.75; s.VswrOut = 1.75;
                s.Mixer = new MixerSpec { LoFreqMhz = 11200.0, Mode = MixerMode.HighSideDown, NfMode = MixerNfMode.Ssb, LoDriveDbm = 15.0, SpurTable = MixerSpurTable.FromPreset(MixerSpurTablePreset.Level13DoubleBalanced) };
                return Mk(id, "ADI", "3–20 GHz", "3–20 GHz 宽带无源混频器 (IF DC–6 GHz)", s);
            }
            default:
                return null;
        }
    }
}
