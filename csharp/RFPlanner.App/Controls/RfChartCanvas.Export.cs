using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

public sealed partial class RfChartCanvas
{
    private ContextMenu BuildExportContextMenu()
    {
        var menu = new ContextMenu();
        PopulateCalloutMenuItems(menu);
        _miResetZoom = new MenuItem { Header = Pick("重置频率缩放", "Reset Frequency Zoom") };
        _miResetZoom.Click += (_, _) => FrequencyZoomResetRequested?.Invoke();
        _miResetZoomSep = new Separator();
        menu.Items.Add(_miResetZoom);
        menu.Items.Add(_miResetZoomSep);
        ConfigureContextMenuLifecycle(menu);

        _miCopy = new MenuItem { Header = Pick("复制高清图表", "Copy Hi-Res Chart") };
        _miCopy.Click += (_, _) =>
        {
            try
            {
                CopyToClipboard(scale: 2.0);
                NotifyToast(Pick("已复制 2× 高清白底图表到剪贴板", "Copied 2× hi-res light-background chart to clipboard"));
            }
            catch (Exception ex)
            {
                NotifyToast(Pick($"复制图表失败：{ex.Message}", $"Copy chart failed: {ex.Message}"));
            }
        };
        _miPng = new MenuItem { Header = Pick("导出 PNG 图片...", "Export PNG Image...") };
        _miPng.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog
            {
                InitialDirectory = WorkspacePaths.ExportsDir(),
                FileName = $"{WorkspacePaths.SanitizeFileName(string.IsNullOrWhiteSpace(_title) ? "rf_chart" : _title)}.png",
                Filter = Pick("PNG 高清图片 (*.png)|*.png", "PNG Image (*.png)|*.png")
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    SaveAsPng(dlg.FileName, scale: 2.0);
                    NotifyToast(Pick($"已导出高清图表：{Path.GetFileName(dlg.FileName)}", $"Exported chart: {Path.GetFileName(dlg.FileName)}"));
                }
                catch (Exception ex)
                {
                    NotifyToast(Pick($"导出图表失败：{ex.Message}", $"Export chart failed: {ex.Message}"));
                }
            }
        };
        _miCsv = new MenuItem { Header = Pick("导出数据 CSV...", "Export Data CSV...") };
        _miCsv.Click += (_, _) =>
        {
            if (_mode == Mode.None) { NotifyToast(Pick("当前图表无有效曲线数据可导出", "No valid chart curve data to export")); return; }
            var dlg = new SaveFileDialog
            {
                InitialDirectory = WorkspacePaths.ExportsDir(),
                FileName = $"{WorkspacePaths.SanitizeFileName(string.IsNullOrWhiteSpace(_title) ? "rf_chart_data" : _title)}.csv",
                Filter = Pick("CSV 数据表 (*.csv)|*.csv", "CSV Data Table (*.csv)|*.csv")
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    ExportCsv(dlg.FileName);
                    NotifyToast(Pick($"已导出曲线数据：{Path.GetFileName(dlg.FileName)}", $"Exported curve data: {Path.GetFileName(dlg.FileName)}"));
                }
                catch (Exception ex)
                {
                    NotifyToast(Pick($"导出数据失败：{ex.Message}", $"Export data failed: {ex.Message}"));
                }
            }
        };
        menu.Items.Add(_miCopy);
        menu.Items.Add(_miPng);
        menu.Items.Add(new Separator());
        menu.Items.Add(_miCsv);
        return menu;
    }

    private void NotifyToast(string msg)
    {
        if (!string.IsNullOrWhiteSpace(msg))
            GlobalToastRequested?.Invoke(msg);
    }

    /// <summary>Renders a print-ready white-background Retina PNG BitmapSource without hover crosshair or double-scaling.</summary>
    public BitmapSource RenderToBitmap(double? widthOverride = null, double? heightOverride = null, double scale = 2.0)
    {
        double w = Math.Max(widthOverride ?? (ActualWidth > 120 ? ActualWidth : 920.0), 320.0);
        double h = Math.Max(heightOverride ?? (ActualHeight > 120 ? ActualHeight : 420.0), 220.0);
        int pxW = Math.Max(1, (int)Math.Ceiling(w * scale));
        int pxH = Math.Max(1, (int)Math.Ceiling(h * scale));

        Point? savedHover = _hoverPt;
        bool savedForceLight = _forceLightExport;
        double? savedDpi = _exportDpiOverride;
        var savedBounds = (_framePlotRect, _frameHasDataBounds, _frameDataXMin, _frameDataXMax, _frameDataYMin, _frameDataYMax, _frameHasRightDataBounds, _frameDataYMinR, _frameDataYMaxR, _frameAxisUnitSig);
        _hoverPt = null;
        _forceLightExport = true;
        _exportDpiOverride = scale;
        try
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                RenderCurrentMode(dc, w, h);
            }
            var rtb = new RenderTargetBitmap(pxW, pxH, 96.0 * scale, 96.0 * scale, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }
        finally
        {
            (_framePlotRect, _frameHasDataBounds, _frameDataXMin, _frameDataXMax, _frameDataYMin, _frameDataYMax, _frameHasRightDataBounds, _frameDataYMinR, _frameDataYMaxR, _frameAxisUnitSig) = savedBounds;
            _exportDpiOverride = savedDpi;
            _forceLightExport = savedForceLight;
            _hoverPt = savedHover;
        }
    }

    public void CopyToClipboard(double scale = 2.0) => Clipboard.SetImage(RenderToBitmap(scale: scale));

    public void SaveAsPng(string path, double? widthOverride = null, double? heightOverride = null, double scale = 2.0)
    {
        var bmp = RenderToBitmap(widthOverride, heightOverride, scale);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        RFPlanner.Core.Storage.WorkspacePaths.WriteAllBytesAtomic(path, ms.ToArray());
    }

    public void ExportCsv(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        switch (_mode)
        {
            case Mode.Line:
                sb.Append(string.IsNullOrWhiteSpace(_xAxisTitle) ? "X" : CsvCell(_xAxisTitle));
                foreach (var sr in _series)
                {
                    string u = string.IsNullOrWhiteSpace(sr.Unit) ? (sr.UseRightAxis ? _rightYUnit : _yUnit) : sr.Unit!;
                    string colName = string.IsNullOrWhiteSpace(u) ? sr.Name : $"{sr.Name} ({u})";
                    sb.Append(',').Append(CsvCell(colName));
                }
                sb.AppendLine();
                for (int i = 0; i < _xLabels.Count; i++)
                {
                    sb.Append(CsvCell(_xLabels[i]));
                    foreach (var sr in _series)
                    {
                        sb.Append(',');
                        if (i < sr.Values.Count && sr.Values[i] is double v && double.IsFinite(v))
                            sb.Append(v.ToString("G6", inv));
                    }
                    sb.AppendLine();
                }
                break;
            case Mode.GroupedBars:
                sb.AppendLine(Pick($"类别,说明,{CsvCell(_barALabel)},{CsvCell(_barBLabel)}", $"Category,Note,{CsvCell(_barALabel)},{CsvCell(_barBLabel)}"));
                foreach (var b in _bars)
                    sb.AppendLine($"{CsvCell(b.Label)},{CsvCell(b.SubLabel)},{b.ValueA.ToString("F3", inv)},{b.ValueB.ToString("F3", inv)}");
                break;
            case Mode.HorizontalBars:
                sb.AppendLine(Pick($"项目,数值({_yUnit})", $"Item,Value({_yUnit})"));
                foreach (var b in _bars)
                    sb.AppendLine($"{CsvCell(b.Label)},{b.ValueA.ToString("F3", inv)}");
                break;
            case Mode.Histogram when _hist != null:
                sb.AppendLine(Pick($"区间中心({_hist.Unit}),样本次数", $"BinCenter({_hist.Unit}),Count"));
                foreach (var (c, cnt) in _hist.Bins)
                    sb.AppendLine($"{c.ToString("F4", inv)},{cnt}");
                break;
            case Mode.Spur when _spur != null:
                sb.AppendLine(_spur.Config.Mode.IsUpConversion() ? Pick("杂散公式,类型,起点RF(MHz),终点RF(MHz),抑制比(dBc),是否带内", "SpurFormula,Type,StartRF(MHz),StopRF(MHz),Level(dBc),InBand") : Pick("杂散公式,类型,起点IF(MHz),终点IF(MHz),抑制比(dBc),是否带内", "SpurFormula,Type,StartIF(MHz),StopIF(MHz),Level(dBc),InBand"));
                foreach (var l in _spur.ChartLines)
                    sb.AppendLine($"{CsvCell(l.Formula)},{(l.IsDesired ? Pick("主信号", "Desired") : $"M={l.M}/N={l.N}")},{l.FIfAtRfStart.ToString("F2", inv)},{l.FIfAtRfStop.ToString("F2", inv)},{l.LevelDbc.ToString("F2", inv)},{(l.InIfBand ? Pick("是", "Yes") : Pick("否", "No"))}");
                break;
            case Mode.SpurSpectrum when _spur != null:
                sb.AppendLine(Pick("信号/杂散公式,类型,起点(MHz),终点(MHz),相对主信号(dBc),绝对电平(dBm),是否带内", "Formula,Type,Start(MHz),Stop(MHz),Level(dBc),Level(dBm),InBand"));
                sb.AppendLine($"{CsvCell(_spur.DesiredFormula + Pick(" (主信号)", " (Desired)"))},{Pick("主信号", "Desired")},{_spur.IfLowMhz.ToString("F2", inv)},{_spur.IfHighMhz.ToString("F2", inv)},0.00,{_spur.DesiredIfDbm.ToString("F2", inv)},{Pick("是", "Yes")}");
                foreach (var sp in _spur.SpectrumSpurs)
                    sb.AppendLine($"{CsvCell(sp.Formula)},{CsvCell(sp.Category)},{sp.SpurMinMhz.ToString("F2", inv)},{sp.SpurMaxMhz.ToString("F2", inv)},{sp.LevelDbc.ToString("F2", inv)},{sp.LevelDbm.ToString("F2", inv)},{(sp.InIfBand ? Pick("是", "Yes") : Pick("否", "No"))}");
                break;
            case Mode.WhatIf when _whatIf != null:
                sb.AppendLine(_whatIf.Mode.IsUpConversion()
                    ? Pick("候选RF(MHz),所需LO(MHz),状态,区间最差杂散(dBc),中心点最差杂散(dBc),主杂散公式,带内杂散数,是否洁净", "CandidateRF(MHz),RequiredLO(MHz),Status,BinWorstSpur(dBc),CenterWorstSpur(dBc),WorstFormula,InBandCount,SpurFree")
                    : Pick("候选IF(MHz),所需LO(MHz),状态,区间最差杂散(dBc),中心点最差杂散(dBc),主杂散公式,带内杂散数,是否洁净", "CandidateIF(MHz),RequiredLO(MHz),Status,BinWorstSpur(dBc),CenterWorstSpur(dBc),WorstFormula,InBandCount,SpurFree"));
                foreach (var b in _whatIf.Bins)
                {
                    string st = !b.IsAchievable ? Pick("不可实现", "Infeasible")
                        : (b.InBandSpurCount == 0 ? Pick("无检出", "Clean") : (b.IsSpurFree ? Pick("达标", "Pass") : Pick("超标", "Fail")));
                    string binWorstStr = (b.IsAchievable && b.InBandSpurCount > 0) ? b.WorstSpurDbc.ToString("F2", inv) : "";
                    string centerWorstStr = (b.IsAchievable && b.CenterWorstSpurDbc.HasValue) ? b.CenterWorstSpurDbc.Value.ToString("F2", inv) : "";
                    sb.AppendLine($"{b.IfCenterMhz.ToString("G9", inv)},{(b.RequiredLoMhz?.ToString("G9", inv) ?? "")},{CsvCell(st)},{binWorstStr},{centerWorstStr},{CsvCell(b.WorstFormula)},{b.InBandSpurCount},{(b.IsSpurFree ? Pick("是", "Yes") : Pick("否", "No"))}");
                }
                break;
            case Mode.Smith: AppendSmithCsv(sb); break;
            case Mode.LogPhaseNoise: AppendLogPnCsv(sb); break;
            case Mode.Constellation: AppendConstellationCsv(sb); break;
        }
        if (sb.Length == 0)
            throw new InvalidOperationException(Pick("当前视图无可导出的有效曲线数据", "No exportable curve data in current view"));
        RFPlanner.Core.Storage.WorkspacePaths.WriteAllTextAtomic(path, sb.ToString(), new UTF8Encoding(true));
    }

    private static string CsvCell(string? raw)
    {
        string s = raw ?? "";
        if (s.Length > 0 && (s[0] == '=' || s[0] == '@' || s[0] == '\t' || s[0] == '\r'
            || ((s[0] == '+' || s[0] == '-') && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))))
            s = "'" + s;
        return (s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r'))
            ? $"\"{s.Replace("\"", "\"\"")}\""
            : s;
    }
}
