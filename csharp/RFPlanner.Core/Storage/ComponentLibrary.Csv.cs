using System.Globalization;
using System.Text;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Storage;

public sealed partial class ComponentLibrary
{
    public void ExportCsv(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        static string Esc(string? raw)
        {
            string s = raw ?? "";
            if (s.Length > 0 && (s[0] == '=' || s[0] == '@' || s[0] == '\t' || s[0] == '\r'
                || ((s[0] == '+' || s[0] == '-') && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
            {
                s = "'" + s;
            }
            return $"\"{s.Replace("\"", "\"\"")}\"";
        }
        var sb = new StringBuilder();
        sb.AppendLine("Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm,Oip2Dbm,Op1dbDbm,VswrIn,VswrOut,Notes,MatchingNotes,MaxPinDbm,DcVoltageV,DcCurrentMa,UnitCost");
        foreach (var e in Entries)
        {
            var st = e.Stage;
            sb.AppendLine(string.Join(",",
                Esc(e.Vendor),
                Esc(st.PartNumber),
                Esc(st.Name),
                Esc(st.Kind.ToString()),
                Esc(e.FreqRange),
                st.GainDb.ToString("0.##", CultureInfo.InvariantCulture),
                st.NfDb.ToString("0.##", CultureInfo.InvariantCulture),
                st.Oip3Dbm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                st.Oip2Dbm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                st.Op1dbDbm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                st.VswrIn.ToString("0.##", CultureInfo.InvariantCulture),
                st.VswrOut.ToString("0.##", CultureInfo.InvariantCulture),
                Esc(e.Notes),
                Esc(e.MatchingNotes),
                st.MaxPinDbm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                st.DcVoltageV > 0.0 ? st.DcVoltageV.ToString("0.##", CultureInfo.InvariantCulture) : "",
                st.DcCurrentMa > 0.0 ? st.DcCurrentMa.ToString("0.##", CultureInfo.InvariantCulture) : "",
                st.UnitCost > 0.0 ? st.UnitCost.ToString("0.##", CultureInfo.InvariantCulture) : ""));
        }
        WriteAtomicUtf8(path, sb.ToString(), bom: true);
    }

    /// <summary>Generates a UTF-8-BOM Excel-friendly CSV batch import template for rapid vendor catalog ingestion.</summary>
    public static void ExportCsvTemplate(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        sb.AppendLine("Vendor,PartNumber,Name,Kind,FreqRange,GainDb,NfDb,Oip3Dbm,Oip2Dbm,Op1dbDbm,VswrIn,VswrOut,Notes,MatchingNotes,MaxPinDbm,DcVoltageV,DcCurrentMa,UnitCost");
        sb.AppendLine(Pick("# Kind 支持英文或中文：Amplifier(放大器) / Filter(滤波器) / SwitchFilterBank(开关滤波组) / Mixer(混频器) / Attenuator(衰减器) / Equalizer(均衡器) / Switch(射频开关) / Splitter(功分器) / Coupler(耦合器) / Limiter(限幅器) / Cable(电缆)", "# Supported Kind values: Amplifier / Filter / SwitchFilterBank / Mixer / Attenuator / Equalizer / Switch / Splitter / Coupler / Limiter / Cable"));
        sb.AppendLine(Pick("# 提示：无源器件 GainDb 填负值（如 -2.0），NF 会自动等于插损；空列可留空；以 # 开头的行导入时自动忽略", "# Tip: Enter negative GainDb for passive parts (e.g. -2.0; NF defaults to loss). Empty columns are optional. Lines starting with # are ignored."));
        sb.AppendLine(Pick("# 示例行（删除行首 # 即可导入）：", "# Sample rows (remove leading # to import):"));
        sb.AppendLine(Pick("# ADI,HMC902-EXAMPLE,宽带低噪放示例,Amplifier,2-18 GHz,20.0,1.8,28.0,,16.0,1.5,1.5,请替换为实测或手册参数,50 Ω 隔直电容,12.0,5.0,80,", "# ADI,HMC902-EXAMPLE,Wideband LNA Sample,Amplifier,2-18 GHz,20.0,1.8,28.0,,16.0,1.5,1.5,Replace with datasheet or measured values,50 Ohm DC block,12.0,5.0,80,"));
        sb.AppendLine(Pick("# ADI,HMC1119-EXAMPLE,宽带数控衰减示例,Attenuator,DC-18 GHz,-3.5,3.5,45.0,,24.0,1.4,1.4,请替换为实测或手册参数,,24.0,3.3,5,", "# ADI,HMC1119-EXAMPLE,Wideband DSA Sample,Attenuator,DC-18 GHz,-3.5,3.5,45.0,,24.0,1.4,1.4,Replace with datasheet or measured values,,24.0,3.3,5,"));
        WriteAtomicUtf8(path, sb.ToString(), bom: true);
    }

    private static void WriteAtomicUtf8(string path, string content, bool bom)
    {
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, content, new UTF8Encoding(bom));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    private static List<LibraryEntry> ParseJsonEntries(string json) =>
        LibraryDatabase.DeserializeValidatedLibraryEntries(json, allowLibraryWrapper: true);

    private static string UnescapeCsvFormulaGuard(string? raw)
    {
        string s = (raw ?? "").Trim();
        if (s.Length >= 2 && s[0] == '\''
            && (s[1] == '=' || s[1] == '@' || s[1] == '\t' || s[1] == '\r'
                || ((s[1] == '+' || s[1] == '-') && !double.TryParse(s[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
        {
            return s[1..];
        }
        return s;
    }

    private static List<LibraryEntry> ParseCsvEntries(string rawCsv)
    {
        var list = new List<LibraryEntry>();
        bool sawFirstDataRow = false;
        int rowNum = 0;
        foreach (var cols in ReadCsvRecords(rawCsv))
        {
            rowNum++;
            if (cols.Count == 0) continue;
            string first = UnescapeCsvFormulaGuard(cols[0]);
            if (string.IsNullOrEmpty(first) && cols.All(string.IsNullOrWhiteSpace)) continue;
            if (cols.Count < 6) continue;
            if (!sawFirstDataRow)
            {
                sawFirstDataRow = true;
                if (first.Equals("Vendor", StringComparison.OrdinalIgnoreCase)
                    || first.Equals("厂商", StringComparison.OrdinalIgnoreCase)
                    || first.Equals("厂家", StringComparison.OrdinalIgnoreCase)
                    || (cols.Count > 1 && cols[1].Trim().Equals("PartNumber", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            var kindOpt = ParseStageKind(cols[3]);
            if (!kindOpt.HasValue) continue;
            var kind = kindOpt.Value;
            var st = Stage.DefaultForKind(kind, $"imp-{list.Count + 1}");
            st.PartNumber = UnescapeCsvFormulaGuard(cols[1]);
            string parsedName = UnescapeCsvFormulaGuard(cols[2]);
            st.Name = string.IsNullOrWhiteSpace(parsedName) ? st.PartNumber : parsedName;

            var mask = CsvProvidedFields.None;
            if (TryParseCsvNum(cols, 5, rowNum, "GainDb", allowClearToken: false, out bool gClear, out double g))
            {
                st.GainDb = kind.IsPassive() ? -Math.Abs(g) : g;
                mask |= CsvProvidedFields.Gain;
            }
            if (TryParseCsvNum(cols, 6, rowNum, "NfDb", allowClearToken: false, out _, out double nf))
            {
                st.NfDb = kind.IsPassive() ? Math.Max(-st.GainDb, 0.0) : Math.Max(nf, 0.0);
                mask |= CsvProvidedFields.Nf;
            }
            else if (kind.IsPassive()) st.NfDb = Math.Max(-st.GainDb, 0.0);

            if (TryParseCsvNum(cols, 7, rowNum, "Oip3Dbm", allowClearToken: true, out bool o3Clear, out double o3))
            {
                st.Oip3Dbm = o3Clear ? null : o3;
                mask |= CsvProvidedFields.Oip3;
            }
            else st.Oip3Dbm = null;

            if (TryParseCsvNum(cols, 8, rowNum, "Oip2Dbm", allowClearToken: true, out bool o2Clear, out double o2))
            {
                st.Oip2Dbm = o2Clear ? null : o2;
                mask |= CsvProvidedFields.Oip2;
            }
            else st.Oip2Dbm = null;

            if (TryParseCsvNum(cols, 9, rowNum, "Op1dbDbm", allowClearToken: true, out bool p1Clear, out double p1))
            {
                st.Op1dbDbm = p1Clear ? null : p1;
                mask |= CsvProvidedFields.Op1db;
            }
            else st.Op1dbDbm = null;

            if (TryParseCsvNum(cols, 10, rowNum, "VswrIn", allowClearToken: false, out _, out double vi))
            {
                st.VswrIn = Math.Clamp(vi, 1.0, 20.0);
                mask |= CsvProvidedFields.VswrIn;
            }
            if (TryParseCsvNum(cols, 11, rowNum, "VswrOut", allowClearToken: false, out _, out double vo))
            {
                st.VswrOut = Math.Clamp(vo, 1.0, 20.0);
                mask |= CsvProvidedFields.VswrOut;
            }
            if (TryParseCsvNum(cols, 14, rowNum, "MaxPinDbm", allowClearToken: true, out bool mpClear, out double mp))
            {
                st.MaxPinDbm = mpClear ? null : mp;
                mask |= CsvProvidedFields.MaxPin;
            }
            else st.MaxPinDbm = null;

            if (TryParseCsvNum(cols, 15, rowNum, "DcVoltageV", allowClearToken: false, out _, out double dv))
            {
                st.DcVoltageV = Math.Max(dv, 0.0);
                mask |= CsvProvidedFields.DcVoltage;
            }
            else st.DcVoltageV = 0.0;

            if (TryParseCsvNum(cols, 16, rowNum, "DcCurrentMa", allowClearToken: false, out _, out double dc))
            {
                st.DcCurrentMa = Math.Max(dc, 0.0);
                mask |= CsvProvidedFields.DcCurrent;
            }
            else st.DcCurrentMa = 0.0;

            if (TryParseCsvNum(cols, 17, rowNum, "UnitCost", allowClearToken: false, out _, out double uc))
            {
                st.UnitCost = Math.Max(uc, 0.0);
                mask |= CsvProvidedFields.UnitCost;
            }
            else st.UnitCost = 0.0;

            st.Vendor = string.IsNullOrWhiteSpace(first) ? "Custom" : first;

            if (kind == StageKind.Filter) st.FilterType = FilterTypeExtensions.InferFromText(st.Name, st.PartNumber) ?? FilterType.BandPass;
            else if (kind == StageKind.Splitter) st.SplitterType = SplitterTypeExtensions.InferFromText(st.Name, st.PartNumber) ?? SplitterType.Way2;
            else if (kind == StageKind.Switch) st.SwitchType = SwitchTypeExtensions.InferFromText(st.Name, st.PartNumber) ?? SwitchType.Spdt;
            else if (kind == StageKind.Attenuator) st.AttenuatorType = AttenuatorTypeExtensions.InferFromText(st.Name, st.PartNumber) ?? AttenuatorType.Dsa;

            string freqRange = cols.Count > 4 ? UnescapeCsvFormulaGuard(cols[4]) : "";
            if (!string.IsNullOrWhiteSpace(freqRange)) mask |= CsvProvidedFields.FreqRange;
            string notes = cols.Count > 12 ? UnescapeCsvFormulaGuard(cols[12]) : "";
            if (cols.Count > 12 && !string.IsNullOrWhiteSpace(notes)) mask |= CsvProvidedFields.Notes;
            string matchNotes = cols.Count > 13 ? UnescapeCsvFormulaGuard(cols[13]) : "";
            if (cols.Count > 13 && !string.IsNullOrWhiteSpace(matchNotes)) mask |= CsvProvidedFields.MatchingNotes;

            var entry = new LibraryEntry
            {
                Id = $"lib-csv-{Guid.NewGuid().ToString("N")[..6]}",
                Vendor = string.IsNullOrWhiteSpace(first) ? "Custom" : first,
                FreqRange = freqRange,
                PackName = "导入器件库",
                Notes = notes,
                MatchingNotes = matchNotes,
                Stage = st,
                CsvFieldMask = mask
            };
            entry.EnsureParsedFreqBounds();
            list.Add(entry);
        }
        return list;
    }

    private static bool TryParseCsvNum(
        List<string> cols, int idx, int rowNum, string colName, bool allowClearToken, out bool isExplicitClear, out double val)
    {
        isExplicitClear = false;
        val = 0.0;
        if (idx >= cols.Count) return false;
        string raw = UnescapeCsvFormulaGuard(cols[idx]);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (allowClearToken && (raw is "-" or "—" or "null" or "NULL"))
        {
            isExplicitClear = true;
            return true;
        }
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && double.IsFinite(val))
            return true;
        throw new InvalidDataException(Pick($"CSV 第 {rowNum} 行「{colName}」数值格式无效：{raw}", $"CSV row {rowNum} column \"{colName}\" has invalid numeric value: {raw}"));
    }

    /// <summary>RFC-4180 multi-line aware CSV record parser (preserves quoted newlines inside Notes/MatchingNotes).</summary>
    private static List<List<string>> ReadCsvRecords(string text)
    {
        var records = new List<List<string>>();
        if (string.IsNullOrEmpty(text)) return records;
        int start = text[0] == '\uFEFF' ? 1 : 0;
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;

        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (!inQuotes && row.Count == 0 && string.IsNullOrWhiteSpace(field.ToString()) && c == '#')
            {
                // Skip entire unquoted # comment line (even with leading spaces) so stray quotes inside comments never swallow subsequent CSV rows,
                // while preserving quoted fields like "#1 RF Labs" exported by ExportCsv.
                field.Clear();
                while (i < text.Length && text[i] != '\r' && text[i] != '\n') i++;
                if (i + 1 < text.Length && text[i] == '\r' && text[i + 1] == '\n') i++;
                continue;
            }
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else
            {
                if (c == '"' && field.Length == 0)
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    row.Add(field.ToString());
                    field.Clear();
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString());
                    field.Clear();
                    records.Add(row);
                    row = new List<string>();
                }
                else
                {
                    field.Append(c);
                }
            }
        }

        if (inQuotes)
            throw new InvalidDataException(Pick("CSV 格式错误：存在未闭合的双引号，已中止导入以避免后续数据错位丢失。", "CSV syntax error: unclosed double quote; import aborted to prevent data corruption."));

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            records.Add(row);
        }
        return records;
    }

    private static StageKind? ParseStageKind(string text)
    {
        string t = (text ?? "").Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (Enum.TryParse<StageKind>(t, true, out var parsed))
            return Enum.IsDefined(parsed) ? parsed : null;
        if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            return null;
        if (t.Contains("ADC", StringComparison.OrdinalIgnoreCase) || t.Contains("模数")) return null;
        if (t.Contains("滤波组") || t.Equals("SFB", StringComparison.OrdinalIgnoreCase)) return StageKind.SwitchFilterBank;
        if (t.Contains("滤波") || t.Equals("FLT", StringComparison.OrdinalIgnoreCase)) return StageKind.Filter;
        if (t.Contains("混频") || t.Equals("MIX", StringComparison.OrdinalIgnoreCase)) return StageKind.Mixer;
        if (t.Contains("衰减") || t.Equals("ATT", StringComparison.OrdinalIgnoreCase)
            || t.Contains("DSA", StringComparison.OrdinalIgnoreCase) || t.Contains("VVA", StringComparison.OrdinalIgnoreCase)) return StageKind.Attenuator;
        if (t.Contains("均衡") || t.Equals("EQ", StringComparison.OrdinalIgnoreCase)) return StageKind.Equalizer;
        if (t.Contains("开关") || t.Equals("SW", StringComparison.OrdinalIgnoreCase)) return StageKind.Switch;
        if (t.Contains("功分") || t.Equals("DIV", StringComparison.OrdinalIgnoreCase)) return StageKind.Splitter;
        if (t.Contains("耦合") || t.Equals("CPL", StringComparison.OrdinalIgnoreCase)) return StageKind.Coupler;
        if (t.Contains("限幅") || t.Equals("LIM", StringComparison.OrdinalIgnoreCase)) return StageKind.Limiter;
        if (t.Contains("电缆") || t.Contains("传输线") || t.Equals("CBL", StringComparison.OrdinalIgnoreCase)) return StageKind.Cable;
        if (t.Contains("放大", StringComparison.Ordinal) || t.Contains("低噪放", StringComparison.Ordinal)
            || t.Contains("功放", StringComparison.Ordinal) || t.Contains("驱动", StringComparison.Ordinal)
            || t.Equals("AMP", StringComparison.OrdinalIgnoreCase) || t.Equals("LNA", StringComparison.OrdinalIgnoreCase)
            || t.Equals("PA", StringComparison.OrdinalIgnoreCase) || t.Equals("VGA", StringComparison.OrdinalIgnoreCase)
            || t.Equals("DVGA", StringComparison.OrdinalIgnoreCase) || t.Contains("Amplifier", StringComparison.OrdinalIgnoreCase))
            return StageKind.Amplifier;
        return null;
    }
}
