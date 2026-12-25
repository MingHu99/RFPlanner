using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class DiagramView
{
    // ─── Export (Unified across Brief, Detailed & Custom Editor!) ───────────────────────────
    private void CommitBeforeExport()
    {
        UiHelpers.CommitFocusedUiEdits(Window.GetWindow(this));
        FlushPendingNodeGroupCommit();
    }

    private void CopyClipboard_Click(object s, RoutedEventArgs e)
    {
        CommitBeforeExport();
        try
        {
            if (_app.DiagramMode == DiagramViewMode.CustomEditor)
                CustomDiagramCanvas.CopyToClipboard(CustomCanvas.Document, scale: 2.0);
            else
                DiagramCanvas.CopyToClipboard(_app.Project, _app.GetCachedEval(), _app.DiagramDetailed, scale: 2.0);
            _app.StatusMessage = Pick(
                "已原生复制 2× 高清原理框图到剪贴板，可直接 Ctrl+V 粘贴到 Word / WPS / PPT",
                "Copied 2× HD block diagram to clipboard (ready to paste with Ctrl+V).");
            _app.Notify();
        }
        catch (Exception ex)
        {
            _app.StatusMessage = Pick($"复制剪贴板失败：{ex.Message}", $"Clipboard copy failed: {ex.Message}");
            _app.Notify();
        }
    }

    private void ExportWordDiagram_Click(object s, RoutedEventArgs e)
    {
        CommitBeforeExport();
        string suffix = _app.DiagramMode switch
        {
            DiagramViewMode.CustomEditor => "custom_diagram.docx",
            DiagramViewMode.Detailed => "detailed_diagram.docx",
            _ => "brief_diagram.docx"
        };
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_{suffix}",
            Filter = Pick("Word 原理框图文档 (*.docx)|*.docx", "Word Block Diagram (*.docx)|*.docx")
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            byte[] pngBytes;
            string title, subtitle;
            CustomDiagramDocument? customDoc = null;
            if (_app.DiagramMode == DiagramViewMode.CustomEditor)
            {
                customDoc = CustomCanvas.Document;
                pngBytes = CustomDiagramCanvas.RenderToPngBytes(customDoc, scale: 2.0);
                title = string.IsNullOrWhiteSpace(customDoc.Title)
                    ? Pick($"{_app.Project.Config.Name} — 系统原理框图", $"{_app.Project.Config.Name} — System Block Diagram")
                    : customDoc.Title;
                subtitle = customDoc.Subtitle;
            }
            else
            {
                var eval = _app.GetCachedEval();
                var bmp = DiagramCanvas.RenderToBitmap(_app.Project, eval, _app.DiagramDetailed, scale: 2.0);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var ms = new MemoryStream();
                enc.Save(ms);
                pngBytes = ms.ToArray();
                title = _app.DiagramDetailed
                    ? Pick($"{_app.Project.Config.Name} — 详细工程原理框图", $"{_app.Project.Config.Name} — Detailed Engineering Block Diagram")
                    : Pick($"{_app.Project.Config.Name} — 简要原理框图", $"{_app.Project.Config.Name} — Brief Block Diagram");
                subtitle = $"{eval.Summary.ActiveStateName}  |  {CascadeEngine.FormatFreq(eval.Summary.EffectiveFreqMhz)} → {CascadeEngine.FormatFreq(eval.Summary.FinalFreqMhz)}  |  Gain {eval.Summary.TotalGainDb:+0.0;-0.0;0.0} dB  |  NF {eval.Summary.TotalNfDb:F2} dB";
            }

            WordReportExporter.ExportSingleDiagramDocx(dlg.FileName, title, subtitle, pngBytes, customDoc);
            _app.StatusMessage = Pick($"已导出 Word 原理框图：{Path.GetFileName(dlg.FileName)}", $"Exported Word diagram: {Path.GetFileName(dlg.FileName)}");
            _app.Notify();
        }
        catch (Exception ex)
        {
            _app.StatusMessage = Pick($"导出 Word 框图失败：{ex.Message}", $"Word diagram export failed: {ex.Message}");
            _app.Notify();
        }
    }

    private void ExportPng_Click(object s, RoutedEventArgs e)
    {
        CommitBeforeExport();
        string suffix = _app.DiagramMode switch
        {
            DiagramViewMode.CustomEditor => "custom_diagram.png",
            DiagramViewMode.Detailed => "detailed_diagram.png",
            _ => "brief_diagram.png"
        };
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_{suffix}",
            Filter = Pick("PNG 高清图片 (*.png)|*.png", "PNG HD Image (*.png)|*.png")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                if (_app.DiagramMode == DiagramViewMode.CustomEditor)
                    CustomDiagramCanvas.SaveAsPng(dlg.FileName, CustomCanvas.Document, scale: 2.0);
                else
                    DiagramCanvas.SaveAsPng(dlg.FileName, _app.Project, _app.GetCachedEval(), _app.DiagramDetailed, scale: 2.0);
                _app.StatusMessage = Pick($"已导出 2× 高清 PNG：{Path.GetFileName(dlg.FileName)}", $"Exported 2× HD PNG: {Path.GetFileName(dlg.FileName)}");
                _app.Notify();
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Pick($"导出 PNG 失败：{ex.Message}", $"PNG export failed: {ex.Message}");
                _app.Notify();
            }
        }
    }

    private void ExportSvg_Click(object s, RoutedEventArgs e)
    {
        CommitBeforeExport();
        string suffix = _app.DiagramMode switch
        {
            DiagramViewMode.CustomEditor => "custom_diagram.svg",
            DiagramViewMode.Detailed => "detailed_diagram.svg",
            _ => "brief_diagram.svg"
        };
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_{suffix}",
            Filter = Pick("SVG 矢量图 (*.svg)|*.svg", "SVG Vector Graphics (*.svg)|*.svg")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                string svg = _app.DiagramMode == DiagramViewMode.CustomEditor
                    ? CustomDiagramExporter.RenderSvg(CustomCanvas.Document)
                    : (_app.DiagramDetailed
                        ? DiagramExporter.RenderDetailedDiagramSvg(_app.Project, _app.GetCachedEval())
                        : DiagramExporter.RenderBriefDiagramSvg(_app.Project, _app.GetCachedEval()));
                File.WriteAllText(dlg.FileName, svg, new UTF8Encoding(false));
                _app.StatusMessage = Pick($"已导出矢量 SVG：{Path.GetFileName(dlg.FileName)}", $"Exported SVG: {Path.GetFileName(dlg.FileName)}");
                _app.Notify();
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Pick($"导出 SVG 失败：{ex.Message}", $"SVG export failed: {ex.Message}");
                _app.Notify();
            }
        }
    }

    private void ExportDrawio_Click(object s, RoutedEventArgs e)
    {
        CommitBeforeExport();
        string suffix = _app.DiagramMode switch
        {
            DiagramViewMode.CustomEditor => "custom_diagram.drawio",
            DiagramViewMode.Detailed => "detailed_diagram.drawio",
            _ => "brief_diagram.drawio"
        };
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_{suffix}",
            Filter = Pick("Draw.io 可编辑框图 (*.drawio)|*.drawio", "Draw.io Diagram (*.drawio)|*.drawio")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                string xml = _app.DiagramMode == DiagramViewMode.CustomEditor
                    ? CustomDiagramExporter.RenderDrawioXml(CustomCanvas.Document)
                    : DiagramExporter.RenderDrawioXml(_app.Project, _app.GetCachedEval(), _app.DiagramDetailed);
                File.WriteAllText(dlg.FileName, xml, new UTF8Encoding(false));
                _app.StatusMessage = Pick($"已导出 Draw.io 框图：{Path.GetFileName(dlg.FileName)}", $"Exported Draw.io diagram: {Path.GetFileName(dlg.FileName)}");
                _app.Notify();
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Pick($"导出 Draw.io 失败：{ex.Message}", $"Draw.io export failed: {ex.Message}");
                _app.Notify();
            }
        }
    }
}
