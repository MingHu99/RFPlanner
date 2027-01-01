using System.Text.RegularExpressions;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.Core.Localization;

/// <summary>
/// Bidirectional ZH &lt;-&gt; EN translator for built-in template, preset, default-stage,
/// custom-diagram, and reference-catalog text. Allows live language switching to update
/// opened template/example content immediately while leaving user-authored custom names untouched.
/// </summary>
public static class PresetTextLocalizer
{
    private static readonly object BuildLock = new();
    private static readonly Regex StagePrefixRx = new(@"^(S\d+(?:\s*·\s*|\s+))(.+)$", RegexOptions.Compiled);
    private static (Dictionary<string, string> ZhToEn, Dictionary<string, string> EnToZh)? _maps;

    private static (Dictionary<string, string> ZhToEn, Dictionary<string, string> EnToZh) GetMaps()
    {
        if (_maps is { } ready) return ready;
        lock (BuildLock)
        {
            if (_maps is { } ready2) return ready2;
            var zhToEn = new Dictionary<string, string>(StringComparer.Ordinal);
            var enToZh = new Dictionary<string, string>(StringComparer.Ordinal);

            void AddPair(string? zh, string? en)
            {
                if (string.IsNullOrWhiteSpace(zh) || string.IsNullOrWhiteSpace(en)) return;
                string z = zh.Trim();
                string e = en.Trim();
                if (string.Equals(z, e, StringComparison.Ordinal)) return;
                zhToEn.TryAdd(z, e);
                enToZh.TryAdd(e, z);
            }

            void PairFilterBank(FilterBankSpec? fbZh, FilterBankSpec? fbEn)
            {
                if (fbZh == null || fbEn == null) return;
                int n = Math.Min(fbZh.Channels.Count, fbEn.Channels.Count);
                for (int i = 0; i < n; i++)
                    AddPair(fbZh.Channels[i].Name, fbEn.Channels[i].Name);
            }

            void PairProject(Func<ChainProject> factory)
            {
                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                var pZh = factory();
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                var pEn = factory();

                AddPair(pZh.Config.Name, pEn.Config.Name);
                AddPair(pZh.Config.DesignNotes, pEn.Config.DesignNotes);

                int sn = Math.Min(pZh.Stages.Count, pEn.Stages.Count);
                for (int i = 0; i < sn; i++)
                {
                    AddPair(pZh.Stages[i].Group, pEn.Stages[i].Group);
                    AddPair(pZh.Stages[i].Name, pEn.Stages[i].Name);
                    PairFilterBank(pZh.Stages[i].FilterBank, pEn.Stages[i].FilterBank);
                }

                int stn = Math.Min(pZh.States.Count, pEn.States.Count);
                for (int i = 0; i < stn; i++)
                    AddPair(pZh.States[i].Name, pEn.States[i].Name);
            }

            var saved = AppLanguage.CaptureState();
            try
            {
                PairProject(() => Presets.BlankChain(includeAmplifier: false));
                PairProject(() => Presets.BlankChain(includeAmplifier: true));
                PairProject(Presets.Broadband2To18GHzRx);
                PairProject(Presets.RfFrontendMatrix);
                PairProject(Presets.DualConversion20StageRx);
                PairProject(Presets.Broadband2To18GHzTx);
                PairProject(Presets.DualConversionTx);
                PairProject(Presets.LimiterLnaFrontEnd);

                // Legacy preset titles (v1.0–v1.2.1) so older saved projects & examples still live-translate cleanly
                AddPair("2-18 GHz 宽带超外差接收机", "2–18 GHz Wideband Superhet Receiver");
                AddPair("2-18 GHz 射频前端 / 开关矩阵", "2–18 GHz RF Front-End & Switch Matrix");
                AddPair("2-18 GHz 双变频宽带接收机 (19级)", "2–18 GHz Dual-Conversion Wideband Receiver (19 Stages)");
                AddPair("2-18 GHz 宽带发射链路 (TX)", "2–18 GHz Wideband Transmit Chain (TX)");
                AddPair("2-18 GHz 二次上变频宽带发射机 (12级)", "2–18 GHz Dual-Upconversion Wideband Transmitter (12 Stages)");
                AddPair("限幅低噪放接收前端 (6级)", "Limiter + LNA Receiver Front-End (6 Stages)");

                foreach (StageKind kind in Enum.GetValues<StageKind>())
                {
                    AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                    var sZh = Stage.DefaultForKind(kind, "id");
                    AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                    var sEn = Stage.DefaultForKind(kind, "id");
                    AddPair(sZh.Group, sEn.Group);
                    AddPair(sZh.Name, sEn.Name);
                    PairFilterBank(sZh.FilterBank, sEn.FilterBank);
                }

                AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                var fbDefZh = FilterBankSpec.DefaultBroadband4Band();
                var catZh = ComponentLibrary.BuiltinBroadbandCatalog();
                AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                var fbDefEn = FilterBankSpec.DefaultBroadband4Band();
                var catEn = ComponentLibrary.BuiltinBroadbandCatalog();

                PairFilterBank(fbDefZh, fbDefEn);

                var catEnById = new Dictionary<string, LibraryEntry>(StringComparer.Ordinal);
                foreach (var e in catEn.Entries)
                    if (!string.IsNullOrEmpty(e.Id)) catEnById[e.Id] = e;

                foreach (var z in catZh.Entries)
                {
                    if (string.IsNullOrEmpty(z.Id) || !catEnById.TryGetValue(z.Id, out var e)) continue;
                    AddPair(z.PackName, e.PackName);
                    AddPair(z.Notes, e.Notes);
                    AddPair(z.MatchingNotes, e.MatchingNotes);
                    AddPair(z.Stage.Group, e.Stage.Group);
                    AddPair(z.Stage.Name, e.Stage.Name);
                    PairFilterBank(z.Stage.FilterBank, e.Stage.FilterBank);
                }

                foreach (DiagramSymbolKind sym in Enum.GetValues<DiagramSymbolKind>())
                {
                    AppLanguage.SetPreference(AppLanguagePreference.ZhHans, notify: false);
                    var mZh = DiagramSymbolCatalog.Get(sym);
                    AppLanguage.SetPreference(AppLanguagePreference.En, notify: false);
                    var mEn = DiagramSymbolCatalog.Get(sym);
                    AddPair(mZh.Category, mEn.Category);
                    AddPair(mZh.PaletteLabel, mEn.PaletteLabel);
                    AddPair(mZh.DefaultTitle, mEn.DefaultTitle);
                }
            }
            finally
            {
                AppLanguage.RestoreState(saved.Pref, saved.Current);
            }

            // Common built-in states, diagram defaults & curated example labels
            AddPair("默认状态", "Default");
            AddPair("默认状态", "Default State");
            AddPair("标称态", "Nominal");
            AddPair("未分组", "Ungrouped");
            AddPair("自定义射频系统原理框图", "Custom RF System Block Diagram");
            AddPair("自定义系统架构原理框图", "Custom System Architecture Diagram");
            AddPair("新建射频系统原理框图", "New RF Block Diagram");
            AddPair("可编辑原理框图", "Editable Block Diagram");
            AddPair("端口", "Ports");
            AddPair("强信号保护态 (+20 dBm 限幅)", "Strong Signal (+20 dBm Limiting)");
            AddPair("内置标准库", "Built-in Standard Library");
            AddPair("用户自定义", "User Custom");
            AddPair("用户保存器件", "User Saved Component");
            AddPair("导入器件库", "Imported Library");
            AddPair("25°C 标称实测", "25°C Nominal Measured");
            AddPair("通带实测 S2P", "In-Band Measured S2P");
            AddPair("射频输入", "RF IN");
            AddPair("中频输出", "IF OUT");
            AddPair("中频 / 射频输出", "IF / RF OUT");
            AddPair("发射输入", "TX IN");
            AddPair("射频输出", "RF OUT");

            // Built-in component library catalog names & groups (for existing SQLite DBs seeded in Chinese)
            AddCatalogPairs(AddPair);

            _maps = (zhToEn, enToZh);
            return _maps.Value;
        }
    }

    private static void AddCatalogPairs(Action<string?, string?> add)
    {
        add("10 dB 定向耦合器", "10 dB Directional Coupler");
        add("11G 超宽带射频放大", "11 GHz Wideband RF Amp");
        add("1分2 宽带功分器", "2-Way Wideband Splitter");
        add("1分3 宽带功分器", "3-Way Wideband Splitter");
        add("1分4 宽带功分网络", "4-Way Wideband Splitter");
        add("1分8 宽带功分网络", "8-Way Wideband Splitter");
        add("20 dB 定向耦合器", "20 dB Directional Coupler");
        add("20G 宽带 6位 DSA", "20 GHz 6-Bit Wideband DSA");
        add("2-18G 4通道开关滤波组", "2–18 GHz 4-Ch Switch Filter Bank");
        add("2-18G 6通道开关滤波组", "2–18 GHz 6-Ch Switch Filter Bank");
        add("2-18G 二功分器", "2–18 GHz 2-Way Splitter");
        add("2-18G 经典双平衡混频", "2–18 GHz Double-Balanced Mixer");
        add("2-18G 正斜率均衡器", "2–18 GHz Positive-Slope Equalizer");
        add("26.5G 分布式宽带放大", "26.5 GHz Distributed Wideband Amp");
        add("3-20G 宽带混频器", "3–20 GHz Wideband Mixer");
        add("5-7G 高功率 GaAs PA", "5–7 GHz High-Power GaAs PA");
        add("6dB 宽带均衡器", "6 dB Wideband Equalizer");
        add("6G 6位 0.5dB DSA", "6 GHz 6-Bit 0.5 dB DSA");
        add("6位 0.25dB 高线性 DSA", "6-Bit 0.25 dB High-Linearity DSA");
        add("6位宽带/中频数控衰减", "6-Bit Wideband / IF DSA");
        add("7位宽带射频数控衰减", "7-Bit Wideband RF DSA");
        add("7位中频/宽带数控衰减", "7-Bit IF / Wideband DSA");
        add("8G 7位 0.25dB DSA", "8 GHz 7-Bit 0.25 dB DSA");
        add("C波段 GaAs 功率放大", "C-Band GaAs Power Amp");
        add("GaN 宽带功放 PA", "GaN Wideband PA");
        add("LTCC 双平衡混频器", "LTCC Double-Balanced Mixer");
        add("PIN 二极管限幅器", "PIN Diode Limiter");
        add("半柔同轴电缆", "Semi-Rigid Coax Cable");
        add("本振/射频驱动", "LO / RF Driver");
        add("超低噪 GaAs LNA", "Ultra-Low-NF GaAs LNA");
        add("超低噪宽带 LNA", "Ultra-Low-NF Wideband LNA");
        add("超高线性三平衡混频", "Ultra-Linear Triple-Balanced Mixer");
        add("超宽带低噪放", "Ultra-Wideband LNA");
        add("超宽带极低噪 LNA", "Ultra-Wideband Low-NF LNA");
        add("带阻/陷波器 BSF", "Band-Stop / Notch Filter (BSF)");
        add("低插损 SPDT 开关", "Low-Loss SPDT Switch");
        add("低插损 SPST 开关", "Low-Loss SPST Switch");
        add("低通滤波器 LPF", "Low-Pass Filter (LPF)");
        add("二次变频", "2nd Conversion");
        add("幅频校正", "Amplitude Equalization");
        add("高隔离宽带 SPDT 开关", "High-Isolation Wideband SPDT");
        add("高频微带传输线", "High-Freq Microstrip Line");
        add("高通滤波器 HPF", "High-Pass Filter (HPF)");
        add("高线性宽带驱动", "High-Linearity Wideband Driver");
        add("高线性宽带双平衡混频", "High-Linearity Double-Balanced Mixer");
        add("高线性射频增益模块", "High-Linearity RF Gain Block");
        add("高线性中频放大", "High-Linearity IF Amp");
        add("高增益射频/中频放大", "High-Gain RF / IF Amp");
        add("功分网络", "Splitter Network");
        add("固定 2dB 匹配衰减", "Fixed 2 dB Matching Pad");
        add("固定 3dB 匹配衰减", "Fixed 3 dB Matching Pad");
        add("固定 6dB 匹配衰减", "Fixed 6 dB Matching Pad");
        add("毫米波变频", "mmWave Conversion");
        add("毫米波宽带 I/Q 混频", "mmWave Wideband I/Q Mixer");
        add("互连损耗", "Interconnect Loss");
        add("级间匹配", "Interstage Match");
        add("开关矩阵", "Switch Matrix");
        add("宽带 I/Q 混频器", "Wideband I/Q Mixer");
        add("宽带 InGaP 增益模块", "Wideband InGaP Gain Block");
        add("宽带 SP4T 矩阵开关", "Wideband SP4T Matrix Switch");
        add("宽带 SP6T 开关", "Wideband SP6T Switch");
        add("宽带 SPDT 开关", "Wideband SPDT Switch");
        add("宽带 SPST 开关", "Wideband SPST Switch");
        add("宽带低噪放 LNA", "Wideband LNA");
        add("宽带高耐受限幅器", "High-Power Wideband Limiter");
        add("宽带驱动放大器", "Wideband Driver Amp");
        add("宽带射频增益模块", "Wideband RF Gain Block");
        add("宽带双级 VPIN 限幅器", "Dual-Stage VPIN Limiter");
        add("宽带双平衡混频器", "Wideband Double-Balanced Mixer");
        add("宽带通用增益模块", "Wideband General Gain Block");
        add("宽带压控衰减器 VVA", "Wideband VVA Attenuator");
        add("末级功放", "Power Amp");
        add("前置放大", "Pre-Amplifier");
        add("射频放大", "RF Amplifier");
        add("射频前端", "RF Front-End");
        add("输出驱动", "Output Driver");
        add("输入切换", "Input Switch");
        add("通道通断", "Channel Switching");
        add("下变频段", "Down-Conversion");
        add("压控模拟衰减器 VVA", "Analog VVA Attenuator");
        add("增益控制", "Gain Control");
        add("中频/射频驱动", "IF / RF Driver");
        add("中频二次混频器", "2nd IF Mixer");
        add("中频声表/LC带通", "IF SAW / LC Bandpass");
        add("中频通道", "IF Channel");
        add("子带预选滤波器", "Sub-Band Preselector");
        add("自检监测", "BIT / Monitor");
    }

    public static string Localize(string? text, UiLanguage? target = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return text ?? "";
        var lang = target ?? AppLanguage.Current;
        var (zhToEn, enToZh) = GetMaps();
        var map = lang == UiLanguage.En ? zhToEn : enToZh;

        string trimmed = text.Trim();
        if (map.TryGetValue(trimmed, out string? mapped))
            return mapped;

        var m = StagePrefixRx.Match(trimmed);
        if (m.Success && map.TryGetValue(m.Groups[2].Value.Trim(), out string? bodyMapped))
            return m.Groups[1].Value + bodyMapped;

        return text;
    }

    public static void LocalizeStageInPlace(Stage stage, UiLanguage? target = null)
    {
        var lang = target ?? AppLanguage.Current;
        stage.Group = Localize(stage.Group, lang);
        stage.Name = Localize(stage.Name, lang);
        if (stage.FilterBank != null)
        {
            foreach (var ch in stage.FilterBank.Channels)
                ch.Name = Localize(ch.Name, lang);
        }
    }

    public static void LocalizeProjectInPlace(ChainProject project, UiLanguage? target = null)
    {
        var lang = target ?? AppLanguage.Current;
        project.Config.Name = Localize(project.Config.Name, lang);
        if (!string.IsNullOrWhiteSpace(project.Config.DesignNotes))
            project.Config.DesignNotes = Localize(project.Config.DesignNotes, lang);

        foreach (var stage in project.Stages)
            LocalizeStageInPlace(stage, lang);

        foreach (var state in project.States)
            state.Name = Localize(state.Name, lang);

        if (project.CustomDiagram is { } doc)
        {
            if (!string.IsNullOrEmpty(doc.Title) && doc.Title.Contains(" — ", StringComparison.Ordinal))
            {
                int sep = doc.Title.LastIndexOf(" — ", StringComparison.Ordinal);
                doc.Title = $"{Localize(doc.Title[..sep], lang)} — {Localize(doc.Title[(sep + 3)..], lang)}";
            }
            else
            {
                doc.Title = Localize(doc.Title, lang);
            }
            if (!string.IsNullOrEmpty(doc.Subtitle))
            {
                int pipe = doc.Subtitle.IndexOf("  |  ", StringComparison.Ordinal);
                doc.Subtitle = pipe > 0
                    ? $"{Localize(doc.Subtitle[..pipe], lang)}{doc.Subtitle[pipe..]}"
                    : Localize(doc.Subtitle, lang);
            }
            foreach (var g in doc.Groups)
                g.Title = Localize(g.Title, lang);
            foreach (var n in doc.Nodes)
            {
                n.Group = Localize(n.Group, lang);
                n.Title = Localize(n.Title, lang);
                n.Subtitle = Localize(n.Subtitle, lang);
            }
        }

        if (project.Config.BandSpecRules != null)
        {
            foreach (var r in project.Config.BandSpecRules)
            {
                if (r != null && !string.IsNullOrWhiteSpace(r.Name))
                    r.Name = Localize(r.Name, lang);
            }
        }
        if (project.Baseline != null && !string.IsNullOrWhiteSpace(project.Baseline.Name))
            project.Baseline.Name = Localize(project.Baseline.Name, lang);

        if (project.Variants != null)
        {
            foreach (var v in project.Variants)
            {
                if (v == null) continue;
                if (!string.IsNullOrWhiteSpace(v.Name)) v.Name = Localize(v.Name, lang);
                if (!string.IsNullOrWhiteSpace(v.Notes)) v.Notes = Localize(v.Notes, lang);
                var sub = v.ToStandaloneProject();
                LocalizeProjectInPlace(sub, lang);
                v.Config = sub.Config;
                v.Stages = sub.Stages;
                v.States = sub.States;
            }
        }
    }

    /// <summary>
    /// Expands a user search query (e.g. English "Splitter", "Coupler", "Double-Balanced") into matching
    /// StageKinds and Chinese catalog aliases so SQLite/in-memory searches find Chinese-seeded built-in parts in English UI.
    /// </summary>
    public static (List<StageKind> MatchingKinds, List<string> MatchingAliases) ExpandLibrarySearch(string query)
    {
        var kinds = new List<StageKind>();
        var aliases = new List<string>();
        if (string.IsNullOrWhiteSpace(query)) return (kinds, aliases);
        string q = query.Trim();
        var (zhToEn, enToZh) = GetMaps();

        foreach (StageKind k in Enum.GetValues<StageKind>())
        {
            if (k.DisplayName().Contains(q, StringComparison.OrdinalIgnoreCase)
                || k.ShortLabel().Contains(q, StringComparison.OrdinalIgnoreCase)
                || k.ToString().Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                kinds.Add(k);
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in zhToEn)
        {
            if (kv.Value.Contains(q, StringComparison.OrdinalIgnoreCase) && seen.Add(kv.Key))
            {
                aliases.Add(kv.Key);
                if (aliases.Count >= 24) break;
            }
        }
        if (aliases.Count < 24)
        {
            foreach (var kv in enToZh)
            {
                if (kv.Value.Contains(q, StringComparison.OrdinalIgnoreCase) && seen.Add(kv.Key))
                {
                    aliases.Add(kv.Key);
                    if (aliases.Count >= 24) break;
                }
            }
        }
        return (kinds, aliases);
    }
}
