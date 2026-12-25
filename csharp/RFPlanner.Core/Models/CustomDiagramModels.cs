using System.Text.Json.Serialization;
using RFPlanner.Core.Localization;

namespace RFPlanner.Core.Models;

/// <summary>Standard IEEE / microwave RF system block diagram symbol catalog.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagramSymbolKind
{
    // Active & Frequency Conversion
    Lna,
    Pa,
    Vga,
    Mixer,
    Multiplier,
    Divider,
    Detector,

    // Passive, Filtering & Signal Routing
    Bpf,
    Lpf,
    Hpf,
    SwitchFilterBank,
    Attenuator,
    Dsa,
    Switch,
    Splitter,
    Coupler,
    Isolator,
    Circulator,
    Equalizer,
    Limiter,
    PhaseShifter,

    // Sources, Ports & Structural Blocks
    Antenna,
    LoSource,
    CrystalRef,
    RfPort,
    Load50,
    SubBlock,
    Note,

    // Power Supply & Embedded Digital Control
    PowerDist,
    DcDcConv,
    LdoReg,
    PowerMonitor,
    McuCtrl,
    FpgaCtrl,
    PllSynth,
    CommBus
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagramPortSide
{
    Left,
    Right,
    Top,
    Bottom
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagramWireKind
{
    RfSignal,
    LoFeed,
    Control,
    Bidirectional,
    PowerRail
}

public sealed class DiagramNode
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("symbol")]
    public DiagramSymbolKind Symbol { get; set; } = DiagramSymbolKind.Lna;

    [JsonPropertyName("title")]
    public string Title { get; set; } = AppLanguage.Pick("低噪放", "LNA");

    [JsonPropertyName("subtitle")]
    public string Subtitle { get; set; } = "";

    [JsonPropertyName("param_text")]
    public string ParamText { get; set; } = "";

    [JsonPropertyName("group")]
    public string Group { get; set; } = "";

    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }

    [JsonPropertyName("width")]
    public double Width { get; set; } = 104.0;

    [JsonPropertyName("height")]
    public double Height { get; set; } = 78.0;

    [JsonPropertyName("flip_h")]
    public bool FlipHorizontal { get; set; }

    [JsonPropertyName("stage_id")]
    public string? StageId { get; set; }

    [JsonPropertyName("unlinked")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UnlinkedFromChain { get; set; }

    public DiagramNode Clone() => new()
    {
        Id = Id,
        Symbol = Symbol,
        Title = Title,
        Subtitle = Subtitle,
        ParamText = ParamText,
        Group = Group,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        FlipHorizontal = FlipHorizontal,
        StageId = StageId,
        UnlinkedFromChain = UnlinkedFromChain
    };
}

public sealed class DiagramWire
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("from_node")]
    public string FromNodeId { get; set; } = "";

    [JsonPropertyName("from_port")]
    public DiagramPortSide FromPort { get; set; } = DiagramPortSide.Right;

    [JsonPropertyName("to_node")]
    public string ToNodeId { get; set; } = "";

    [JsonPropertyName("to_port")]
    public DiagramPortSide ToPort { get; set; } = DiagramPortSide.Left;

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("kind")]
    public DiagramWireKind Kind { get; set; } = DiagramWireKind.RfSignal;

    [JsonPropertyName("orthogonal")]
    public bool Orthogonal { get; set; } = true;

    public DiagramWire Clone() => new()
    {
        Id = Id,
        FromNodeId = FromNodeId,
        FromPort = FromPort,
        ToNodeId = ToNodeId,
        ToPort = ToPort,
        Label = Label,
        Kind = Kind,
        Orthogonal = Orthogonal
    };
}

public sealed class DiagramGroupBox
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("title")]
    public string Title { get; set; } = AppLanguage.Pick("子系统区域", "Subsystem Region");

    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }

    [JsonPropertyName("width")]
    public double Width { get; set; } = 300.0;

    [JsonPropertyName("height")]
    public double Height { get; set; } = 150.0;

    [JsonPropertyName("color_key")]
    public string ColorKey { get; set; } = "slate";

    [JsonPropertyName("auto_fit")]
    public bool AutoFit { get; set; } = true;

    public DiagramGroupBox Clone() => new()
    {
        Id = Id,
        Title = Title,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        ColorKey = ColorKey,
        AutoFit = AutoFit
    };
}

public sealed class CustomDiagramDocument
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = AppLanguage.Pick("自定义射频原理框图", "Custom RF Block Diagram");

    [JsonPropertyName("subtitle")]
    public string Subtitle { get; set; } = "";

    [JsonPropertyName("show_grid")]
    public bool ShowGrid { get; set; } = true;

    [JsonPropertyName("snap_to_grid")]
    public bool SnapToGrid { get; set; } = true;

    [JsonPropertyName("show_groups")]
    public bool ShowGroups { get; set; } = true;

    [JsonPropertyName("nodes")]
    public List<DiagramNode> Nodes { get; set; } = new();

    [JsonPropertyName("wires")]
    public List<DiagramWire> Wires { get; set; } = new();

    [JsonPropertyName("groups")]
    public List<DiagramGroupBox> Groups { get; set; } = new();

    public CustomDiagramDocument Clone() => new()
    {
        Title = Title,
        Subtitle = Subtitle,
        ShowGrid = ShowGrid,
        SnapToGrid = SnapToGrid,
        ShowGroups = ShowGroups,
        Nodes = Nodes?.Where(n => n != null).Select(n => n.Clone()).ToList() ?? new List<DiagramNode>(),
        Wires = Wires?.Where(w => w != null).Select(w => w.Clone()).ToList() ?? new List<DiagramWire>(),
        Groups = Groups?.Where(g => g != null).Select(g => g.Clone()).ToList() ?? new List<DiagramGroupBox>()
    };
}

public readonly record struct DiagramSymbolMeta(
    DiagramSymbolKind Kind,
    string CategoryZh,
    string CategoryEn,
    string PaletteLabelZh,
    string PaletteLabelEn,
    string DefaultTitleZh,
    string DefaultTitleEn,
    string DefaultSubtitleZh,
    string DefaultSubtitleEn,
    double DefaultWidth,
    double DefaultHeight)
{
    public string Category => AppLanguage.Pick(CategoryZh, CategoryEn);
    public string PaletteLabel => AppLanguage.Pick(PaletteLabelZh, PaletteLabelEn);
    public string DefaultTitle => AppLanguage.Pick(DefaultTitleZh, DefaultTitleEn);
    public string DefaultSubtitle => AppLanguage.Pick(DefaultSubtitleZh, DefaultSubtitleEn);
}

public static class DiagramSymbolCatalog
{
    public static readonly IReadOnlyList<DiagramSymbolMeta> All =
    [
        // Active / Conversion
        new(DiagramSymbolKind.Lna, "有源 / 变频", "Active / Conversion", "低噪放 LNA", "LNA", "低噪放", "LNA", "LNA", "LNA", 104, 78),
        new(DiagramSymbolKind.Pa, "有源 / 变频", "Active / Conversion", "功放 PA", "Power Amp (PA)", "功率放大器", "Power Amp", "PA", "PA", 104, 78),
        new(DiagramSymbolKind.Vga, "有源 / 变频", "Active / Conversion", "可变增益 VGA", "VGA", "可变增益放大", "VGA", "VGA", "VGA", 104, 78),
        new(DiagramSymbolKind.Mixer, "有源 / 变频", "Active / Conversion", "混频器 MIX", "Mixer", "混频器", "Mixer", "Mixer", "Mixer", 104, 78),
        new(DiagramSymbolKind.Multiplier, "有源 / 变频", "Active / Conversion", "倍频器 ×N", "Multiplier ×N", "倍频器", "Multiplier", "×2", "×2", 104, 78),
        new(DiagramSymbolKind.Divider, "有源 / 变频", "Active / Conversion", "分频器 ÷N", "Divider ÷N", "分频器", "Divider", "÷2", "÷2", 104, 78),
        new(DiagramSymbolKind.Detector, "有源 / 变频", "Active / Conversion", "检波器 DET", "Detector", "功率检波器", "Detector", "DET", "DET", 104, 78),

        // Passive / Filter / Path
        new(DiagramSymbolKind.Bpf, "无源 / 通道", "Passive / Filter", "带通 BPF", "Band-Pass (BPF)", "带通滤波器", "Band-Pass Filter", "BPF", "BPF", 104, 78),
        new(DiagramSymbolKind.Lpf, "无源 / 通道", "Passive / Filter", "低通 LPF", "Low-Pass (LPF)", "低通滤波器", "Low-Pass Filter", "LPF", "LPF", 104, 78),
        new(DiagramSymbolKind.Hpf, "无源 / 通道", "Passive / Filter", "高通 HPF", "High-Pass (HPF)", "高通滤波器", "High-Pass Filter", "HPF", "HPF", 104, 78),
        new(DiagramSymbolKind.SwitchFilterBank, "无源 / 通道", "Passive / Filter", "开关滤波组", "Filter Bank (SFB)", "预选滤波组", "Filter Bank", "SFB", "SFB", 108, 78),
        new(DiagramSymbolKind.Attenuator, "无源 / 通道", "Passive / Filter", "固定衰减 ATT", "Fixed Atten", "固定衰减器", "Attenuator", "ATT", "ATT", 104, 78),
        new(DiagramSymbolKind.Dsa, "无源 / 通道", "Passive / Filter", "数控衰减 DSA", "Step Atten (DSA)", "数控衰减器", "DSA", "DSA", "DSA", 104, 78),
        new(DiagramSymbolKind.Switch, "无源 / 通道", "Passive / Filter", "射频开关 SW", "RF Switch", "射频开关", "RF Switch", "SPDT", "SPDT", 104, 78),
        new(DiagramSymbolKind.Splitter, "无源 / 通道", "Passive / Filter", "功分器 SPL", "Power Divider", "功分器", "Divider", "1:2", "1:2", 104, 78),
        new(DiagramSymbolKind.Coupler, "无源 / 通道", "Passive / Filter", "耦合器 CPL", "Coupler", "定向耦合器", "Coupler", "10 dB", "10 dB", 104, 78),
        new(DiagramSymbolKind.Isolator, "无源 / 通道", "Passive / Filter", "隔离器 ISO", "Isolator", "隔离器", "Isolator", "ISO", "ISO", 104, 78),
        new(DiagramSymbolKind.Circulator, "无源 / 通道", "Passive / Filter", "环形器 CIR", "Circulator", "环形器", "Circulator", "CIR", "CIR", 104, 78),
        new(DiagramSymbolKind.Equalizer, "无源 / 通道", "Passive / Filter", "均衡器 EQ", "Equalizer", "幅频均衡器", "Equalizer", "EQ", "EQ", 104, 78),
        new(DiagramSymbolKind.Limiter, "无源 / 通道", "Passive / Filter", "限幅器 LIM", "Limiter", "输入限幅器", "Limiter", "LIM", "LIM", 104, 78),
        new(DiagramSymbolKind.PhaseShifter, "无源 / 通道", "Passive / Filter", "移相器 PS", "Phase Shifter", "数控移相器", "Phase Shifter", "6-bit", "6-bit", 104, 78),

        // Source / Port / Block
        new(DiagramSymbolKind.Antenna, "源 / 端口 / 框", "Source / Port", "天线 ANT", "Antenna", "射频天线", "Antenna", "ANT", "ANT", 92, 78),
        new(DiagramSymbolKind.LoSource, "源 / 端口 / 框", "Source / Port", "本振源 LO", "LO Source", "本振源", "LO Source", "LO", "LO", 96, 78),
        new(DiagramSymbolKind.CrystalRef, "源 / 端口 / 框", "Source / Port", "参考源 REF", "Ref Clock", "参考晶振", "Ref Osc", "100 MHz", "100 MHz", 96, 78),
        new(DiagramSymbolKind.RfPort, "源 / 端口 / 框", "Source / Port", "端口 PORT", "RF Port", "RF IN", "RF IN", "", "", 84, 52),
        new(DiagramSymbolKind.Load50, "源 / 端口 / 框", "Source / Port", "负载 50Ω", "50 Ω Load", "匹配负载", "50 Ω Load", "50 Ω", "50 Ω", 84, 72),
        new(DiagramSymbolKind.SubBlock, "源 / 端口 / 框", "Source / Port", "功能模块框", "Subsystem Block", "频率综合器", "Synthesizer", "子系统", "Subsystem", 128, 60),
        new(DiagramSymbolKind.Note, "源 / 端口 / 框", "Source / Port", "文字标注", "Text Note", "注释说明", "Annotation", "", "", 132, 40),

        // Power / Digital Control
        new(DiagramSymbolKind.PowerDist, "电源 / 数字控制", "Power / Digital", "电源分配 PDU", "Power Dist (PDU)", "电源分配", "Power Dist", "PDU", "PDU", 108, 78),
        new(DiagramSymbolKind.DcDcConv, "电源 / 数字控制", "Power / Digital", "DC-DC 变换", "DC-DC Converter", "一次转二次电", "DC-DC Conv", "DC-DC", "DC-DC", 108, 78),
        new(DiagramSymbolKind.LdoReg, "电源 / 数字控制", "Power / Digital", "LDO 稳压", "LDO Regulator", "低噪稳压", "LDO Reg", "LDO", "LDO", 104, 78),
        new(DiagramSymbolKind.PowerMonitor, "电源 / 数字控制", "Power / Digital", "V/I/T 监测", "V/I/T Monitor", "电参温度监测", "V/I/T Monitor", "V/I/T", "V/I/T", 108, 78),
        new(DiagramSymbolKind.McuCtrl, "电源 / 数字控制", "Power / Digital", "单片机 MCU", "MCU", "主控 MCU", "Main MCU", "MCU", "MCU", 108, 78),
        new(DiagramSymbolKind.FpgaCtrl, "电源 / 数字控制", "Power / Digital", "逻辑控制 FPGA", "FPGA", "逻辑控制", "FPGA Control", "FPGA", "FPGA", 108, 78),
        new(DiagramSymbolKind.PllSynth, "电源 / 数字控制", "Power / Digital", "频综 PLL", "PLL Synth", "频率综合器", "PLL Synth", "PLL", "PLL", 108, 78),
        new(DiagramSymbolKind.CommBus, "电源 / 数字控制", "Power / Digital", "通信接口 BUS", "Comm Bus", "对外通信接口", "Comm Bus", "SPI/CAN/ETH", "SPI/CAN/ETH", 112, 78)
    ];

    public static DiagramSymbolMeta Get(DiagramSymbolKind kind)
    {
        foreach (var m in All)
            if (m.Kind == kind) return m;
        return All[0];
    }
}
