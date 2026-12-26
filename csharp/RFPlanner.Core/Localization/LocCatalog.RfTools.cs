namespace RFPlanner.Core.Localization;

public static partial class Loc
{
    private static void RegisterRfToolsCatalog()
    {
        // Top-level RF Tools tabs
        Register("RfTools.Tab.TLine", "微带线 / 传输线阻抗", "Microstrip & T-Line");
        Register("RfTools.Tab.Calculators", "射频工程计算器", "RF Calculators");
        Register("RfTools.Tab.Matching", "阻抗匹配", "Impedance Match");
        Register("Match.Preset", "阻抗预设", "Impedance preset");
        Register("Match.Custom", "自定义", "Custom");
        Register("Match.Pa", "50 Ω → 12 − j18 Ω (PA)", "50 Ω → 12 − j18 Ω (PA)");
        Register("Match.High", "50 Ω → 200 Ω", "50 Ω → 200 Ω");
        Register("Match.Lna", "50 Ω → 15 + j25 Ω (LNA)", "50 Ω → 15 + j25 Ω (LNA)");
        Register("Match.Frequency", "设计频率 f₀", "Design frequency f₀");
        Register("Match.Mhz", "MHz", "MHz");
        Register("Match.Ghz", "GHz", "GHz");
        Register("Match.Source", "源 ZS · R + jX (Ω)", "Source ZS · R + jX (Ω)");
        Register("Match.Load", "负载 ZL · R + jX (Ω)", "Load ZL · R + jX (Ω)");
        Register("Match.Reference", "圆图 Z₀ (Ω)", "Smith Z₀ (Ω)");
        Register("Match.Topology", "拓扑", "Topology");
        Register("Match.Auto", "自动 · 全部", "Auto · All");
        Register("Match.L", "L 型", "L");
        Register("Match.Pi", "Π 型", "Pi");
        Register("Match.T", "T 型", "T");
        Register("Match.Loaded", "负载 Q", "Loaded Q");
        Register("Match.Inductor", "电感 QL", "Inductor QL");
        Register("Match.Capacitor", "电容 QC", "Capacitor QC");
        Register("Match.Ideal", "留空或 ∞ 表示理想元件", "Blank or ∞ for ideal parts");
        Register("Match.Smith", "史密斯圆图", "Smith chart");
        Register("Match.Response", "频率响应", "Response");
        Register("Match.Grid", "导纳网格", "Y grid");
        Register("Match.Candidates", "匹配方案 · 负载 → 源", "Solutions · Load → Source");
        Register("Match.Bandwidth", "带宽 · S11 ≤ −10 dB", "BW · S11 ≤ −10 dB");
        Register("RfTools.Subtitle", "独立工程工具箱 · 无需修改当前链路即可随时计算", "Standalone RF utilities — compute anytime without modifying the active chain");

        // Transmission Line Topologies
        Register("TLine.Kind.Microstrip", "单端微带线 (Microstrip)", "Microstrip (Single-Ended)");
        Register("TLine.Kind.Coupled", "差分 / 耦合微带线 (Coupled)", "Coupled / Diff Microstrip");
        Register("TLine.Kind.Cpwg", "共面接地波导 (CPWG)", "Grounded CPW (CPWG)");
        Register("TLine.Kind.Stripline", "对称带状线 (Stripline)", "Symmetric Stripline");

        // Left Config Card
        Register("TLine.Sec.Stackup", "叠层与板材参数", "Substrate & Stackup");
        Register("TLine.Sec.Geometry", "几何尺寸与频率", "Geometry & Frequency");
        Register("TLine.Sec.Synth", "阻抗综合反算 (Z0 / θ → W / L)", "Impedance Synthesis (Z0 / θ → W / L)");
        Register("TLine.Preset.Label", "常用板材预设", "Substrate Preset");
        Register("TLine.Preset.Custom", "自定义板材", "Custom Substrate");
        Register("TLine.Metal.Label", "导体金属", "Conductor");
        Register("TLine.Unit.Label", "尺寸单位", "Length Unit");
        Register("TLine.Er", "介电常数 εr", "Dielectric εr");
        Register("TLine.TanD", "损耗角正切 tanδ", "Loss Tangent tanδ");
        Register("TLine.Height", "介质厚度 H", "Height H");
        Register("TLine.StriplineB", "总介质厚度 B", "Total Spacing B");
        Register("TLine.CopperT", "铜厚 T", "Copper T");
        Register("TLine.Roughness", "粗糙度 Rq (µm)", "Roughness Rq (µm)");
        Register("TLine.Freq", "工作频率 f (GHz)", "Frequency f (GHz)");
        Register("TLine.Width", "线宽 W", "Trace Width W");
        Register("TLine.Spacing", "线间距 S", "Trace Spacing S");
        Register("TLine.Gap", "共面间隙 G", "Coplanar Gap G");
        Register("TLine.Length", "物理长度 L", "Physical Length L");
        Register("TLine.TargetZ", "目标阻抗 Z0 (Ω)", "Target Z0 (Ω)");
        Register("TLine.TargetZDiff", "目标差分 Zdiff (Ω)", "Target Zdiff (Ω)");
        Register("TLine.TargetDeg", "目标电长度 θ (°)", "Target θ (°)");
        Register("TLine.TargetDegTip", "留空仅反算线宽 W；填写如 90 或 180 可同步反算 λ/4 或 λ/2 物理长度 L",
            "Leave blank to synthesize W only; enter e.g. 90 or 180 to also solve physical length L");
        Register("TLine.SynthBtn", "综合反算 W / L", "Synthesize W / L");
        Register("TLine.SynthTip", "根据目标阻抗（及可选目标电长度）精确反算线宽 W 与物理长度 L",
            "Invert exact forward model to solve trace width W and optional length L");

        // Right Cross-Section & Engineering Readout Cards
        Register("TLine.View.CrossSection", "实时叠层截面示意", "Live Cross-Section");
        Register("TLine.View.Results", "阻抗、传播与损耗结果", "Impedance, Propagation & Loss");
        Register("TLine.Kpi.Z0", "特征阻抗 Z0(f)", "Impedance Z0(f)");
        Register("TLine.Kpi.ZDiff", "差分阻抗 Zdiff", "Diff Impedance Zdiff");
        Register("TLine.Kpi.ErEff", "等效介电常数 ε_eff", "Effective ε_eff");
        Register("TLine.Kpi.LambdaG", "导波波长 λg", "Guided λg");
        Register("TLine.Kpi.ElecLen", "电长度 / 时延", "Elec. Length / Delay");
        Register("TLine.Kpi.TotalLoss", "总插损 (L)", "Total Loss (L)");
        Register("TLine.Kpi.SkinWeff", "趋肤深度 / 等效宽", "Skin Depth / Weff");
        Register("TLine.Row.Z0Static", "准静态 Z0(0) / 频散差", "Quasi-Static Z0(0) / ΔZ");
        Register("TLine.Row.EvenOdd", "偶模 Z0e / 奇模 Z0o", "Even Z0e / Odd Z0o");
        Register("TLine.Row.CommCpl", "共模 Zcomm / 耦合度", "Common Zcomm / Coupling");
        Register("TLine.Row.ErModes", "偶模 ε_eff,e / 奇模 ε_eff,o", "Even ε_eff,e / Odd ε_eff,o");
        Register("TLine.Row.QuarterWave", "四分之一波长 λg/4", "Quarter-Wave λg/4");
        Register("TLine.Row.VpDelay", "相速比 v_p/c / 单位时延", "Velocity v_p/c / Delay");
        Register("TLine.Row.LossBreakdown", "导体损耗 αc / 介质损耗 αd", "Conductor αc / Dielectric αd");
        Register("TLine.Row.TotalAtten", "单位长度总衰减 α", "Total Attenuation α");
        Register("TLine.Row.Cutoff", "高次模参考截止 f_c", "Higher-Order Mode Cutoff");
    }
}
