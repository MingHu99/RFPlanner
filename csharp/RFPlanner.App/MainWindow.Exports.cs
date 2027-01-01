using System.IO;
using System.Windows;
using Microsoft.Win32;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App;

public partial class MainWindow
{
    private async void ExportWord_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_proposal.docx",
            Filter = Loc.Get("FileFilter.Word")
        };
        if (dlg.ShowDialog() == true)
        {
            TopExportBtn.IsEnabled = false;
            try
            {
                var eval = _app.GetCachedEval();
                byte[] briefPng = RenderDiagramPngBytes(_app.Project, eval, detailed: false);
                byte[] detailedPng = RenderDiagramPngBytes(_app.Project, eval, detailed: true);
                byte[]? customPng = (_app.Project.CustomDiagram?.Nodes.Count ?? 0) > 0
                    ? CustomDiagramCanvas.RenderToPngBytes(_app.Project.CustomDiagram!, scale: 2.0)
                    : null;
                _app.SyncActiveVariantFromCurrent();
                var projSnap = _app.Project.Clone();
                var s2pSnap = new Dictionary<string, Touchstone2Port>(_app.S2pMap, StringComparer.Ordinal);
                var mcSnap = _app.McConfig.Clone();
                var pnSnap = (_app.Project.PhaseNoiseProfiles ?? []).Select(p => p.Clone()).ToList();
                var reusableMc = _app.GetReusableMonteCarloForReport();
                int spurOrd = _app.SpurMaxOrder;
                string outPath = dlg.FileName;
                string? projDir = !string.IsNullOrWhiteSpace(_app.CurrentFilePath) ? Path.GetDirectoryName(_app.CurrentFilePath) : null;
                _app.SetStatus(AppLanguage.Pick("正在生成 Word 报告…", "Generating Word report…"), StatusSeverity.Info);
                _app.NotifyShellMeta();
                await Task.Run(() => WordReportExporter.ExportProposalDocx(
                    outPath, projSnap, eval, s2pSnap, mcSnap, pnSnap,
                    briefPng, detailedPng, customPng, spurMaxOrderOverride: spurOrd, precomputedMc: reusableMc, projectDir: projDir));
                if (IsLoaded)
                {
                    _app.StatusMessage = Loc.Format("Status.ExportWordOk", Path.GetFileName(outPath));
                    _app.NotifyShellMeta();
                }
            }
            catch (Exception ex)
            {
                if (IsLoaded)
                {
                    _app.StatusMessage = Loc.Format("Status.ExportWordFail", ex.Message);
                    _app.NotifyShellMeta();
                }
            }
            finally
            {
                if (IsLoaded) TopExportBtn.IsEnabled = true;
            }
        }
    }

    private void ExportExcel_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_link_budget.xlsx",
            Filter = Loc.Get("FileFilter.Excel")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _app.SyncActiveVariantFromCurrent();
                string? projDir = !string.IsNullOrWhiteSpace(_app.CurrentFilePath) ? Path.GetDirectoryName(_app.CurrentFilePath) : null;
                ExcelExporter.ExportWorkbookXlsx(dlg.FileName, _app.Project, _app.GetCachedEval(), _app.S2pMap, spurMaxOrderOverride: _app.SpurMaxOrder, projectDir: projDir);
                _app.StatusMessage = Loc.Format("Status.ExportExcelOk", Path.GetFileName(dlg.FileName));
                _app.Notify();
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Loc.Format("Status.ExportExcelFail", ex.Message);
                _app.Notify();
            }
        }
    }

    private async void ExportReport_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_review_report.html",
            Filter = Loc.Get("FileFilter.Html")
        };
        if (dlg.ShowDialog() == true)
        {
            TopExportBtn.IsEnabled = false;
            try
            {
                _app.SyncActiveVariantFromCurrent();
                var eval = _app.GetCachedEval();
                var projSnap = _app.Project.Clone();
                var s2pSnap = new Dictionary<string, Touchstone2Port>(_app.S2pMap, StringComparer.Ordinal);
                var mcSnap = _app.McConfig.Clone();
                var pnSnap = (_app.Project.PhaseNoiseProfiles ?? []).Select(p => p.Clone()).ToList();
                var reusableMc = _app.GetReusableMonteCarloForReport();
                int spurOrd = _app.SpurMaxOrder;
                string outPath = dlg.FileName;
                string? projDir = !string.IsNullOrWhiteSpace(_app.CurrentFilePath) ? Path.GetDirectoryName(_app.CurrentFilePath) : null;
                _app.SetStatus(AppLanguage.Pick("正在生成 HTML 报告…", "Generating HTML report…"), StatusSeverity.Info);
                _app.NotifyShellMeta();
                await Task.Run(() => ReportExporter.ExportReviewReportHtml(
                    outPath, projSnap, eval, s2pSnap, mcSnap, pnSnap,
                    spurMaxOrderOverride: spurOrd, precomputedMc: reusableMc, projectDir: projDir));
                if (IsLoaded)
                {
                    _app.StatusMessage = Loc.Format("Status.ExportHtmlOk", Path.GetFileName(outPath));
                    _app.NotifyShellMeta();
                }
            }
            catch (Exception ex)
            {
                if (IsLoaded)
                {
                    _app.StatusMessage = Loc.Format("Status.ExportHtmlFail", ex.Message);
                    _app.NotifyShellMeta();
                }
            }
            finally
            {
                if (IsLoaded) TopExportBtn.IsEnabled = true;
            }
        }
    }

    private void ExportCsv_Click(object s, RoutedEventArgs e)
    {
        UiHelpers.CommitFocusedUiEdits(this);
        var dlg = new SaveFileDialog
        {
            InitialDirectory = WorkspacePaths.ExportsDir(),
            FileName = $"{WorkspacePaths.SanitizeFileName(_app.Project.Config.Name)}_cascade.csv",
            Filter = Loc.Get("FileFilter.Csv")
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                ProjectStorage.ExportCascadeCsv(dlg.FileName, _app.Project, _app.GetCachedEval());
                _app.StatusMessage = Loc.Format("Status.ExportCsvOk", Path.GetFileName(dlg.FileName));
                _app.Notify();
            }
            catch (Exception ex)
            {
                _app.StatusMessage = Loc.Format("Status.ExportCsvFail", ex.Message);
                _app.Notify();
            }
        }
    }
}
