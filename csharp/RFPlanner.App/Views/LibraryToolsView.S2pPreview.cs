using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// C2 Enhancements for Component Library:
/// 1) Cached vector S21/S11 mini-curve preview inside the S2P section of the detail drawer;
/// 2) Custom numeric condition filters (frequency coverage, Min Gain, Max NF, Min OIP3) &amp; one-click "Match Active Stage";
/// 3) Direct footer "Replace S{n}" button with live ΔGain / ΔNF preview tooltip.
/// </summary>
public partial class LibraryToolsView
{
    private readonly Dictionary<string, (DateTime UtcWrite, Touchstone2Port? Data)> _s2pPreviewCache = new(StringComparer.OrdinalIgnoreCase);

    private Touchstone2Port? LoadCachedS2pForPreview(string fullPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath)) return null;
            var writeUtc = File.GetLastWriteTimeUtc(fullPath);
            if (_s2pPreviewCache.TryGetValue(fullPath, out var cached) && cached.UtcWrite == writeUtc)
                return cached.Data;
            if (_s2pPreviewCache.Count >= 48) _s2pPreviewCache.Clear();
            var parsed = ProjectStorage.LoadTouchstoneFile(fullPath);
            _s2pPreviewCache[fullPath] = (writeUtc, parsed);
            return parsed;
        }
        catch
        {
            return null;
        }
    }

    private double? ResolveActiveStageOperatingFreqMhz()
    {
        var eval = _app.GetCachedEval();
        if (_app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < eval.Stages.Count)
            return eval.Stages[_app.SelectedStageIndex].FreqInMhz;
        return eval.Summary.EffectiveFreqMhz > 0 ? eval.Summary.EffectiveFreqMhz : null;
    }

    private void UpdateDrawerS2pPreview(LibraryEntry entry)
    {
        var asset = entry.DefaultS2pAsset;
        if (asset == null)
        {
            DrawerS2pPreviewHost.Visibility = Visibility.Collapsed;
            DrawerS2pPreview.SetData(null, null);
            return;
        }

        string? fullPath = _app.Library.ResolveAssetFullPath(asset);
        var ts = !string.IsNullOrWhiteSpace(fullPath) ? LoadCachedS2pForPreview(fullPath) : null;
        if (ts == null || ts.Points.Count < 2)
        {
            DrawerS2pPreviewHost.Visibility = Visibility.Collapsed;
            DrawerS2pPreview.SetData(null, null);
            return;
        }

        double? opFreq = ResolveActiveStageOperatingFreqMhz();
        DrawerS2pPreview.SetData(ts, opFreq);

        double fMin = ts.Points[0].FreqMhz;
        double fMax = ts.Points[^1].FreqMhz;
        if (opFreq is double fOp && fOp > 0.0)
        {
            bool covered = fOp >= fMin - 1e-3 && fOp <= fMax + 1e-3;
            if (covered)
            {
                var pt = ts.SampleAt(fOp);
                double s21Db = S2pPoint.ComplexDb(pt.S21);
                double s11Db = S2pPoint.ComplexDb(pt.S11);
                DrawerS2pPreviewMeta.Text = Pick(
                    $"✓ 覆盖 {CascadeEngine.FormatFreq(fOp)}：S21 {s21Db:+0.0;-0.0;0.0} dB · S11 {s11Db:0.0} dB",
                    $"✓ Covers {CascadeEngine.FormatFreq(fOp)}: S21 {s21Db:+0.0;-0.0;0.0} dB · S11 {s11Db:0.0} dB");
                DrawerS2pPreviewMeta.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
            }
            else
            {
                DrawerS2pPreviewMeta.Text = Pick(
                    $"⚠ 实测 {CascadeEngine.FormatFreq(fMin)}~{CascadeEngine.FormatFreq(fMax)}（未覆盖 {CascadeEngine.FormatFreq(fOp)}）",
                    $"⚠ Measured {CascadeEngine.FormatFreq(fMin)}–{CascadeEngine.FormatFreq(fMax)} (outside {CascadeEngine.FormatFreq(fOp)})");
                DrawerS2pPreviewMeta.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
            }
        }
        else
        {
            DrawerS2pPreviewMeta.Text = Pick(
                $"实测 {CascadeEngine.FormatFreq(fMin)} ~ {CascadeEngine.FormatFreq(fMax)} ({ts.Points.Count} 点)",
                $"Measured {CascadeEngine.FormatFreq(fMin)}–{CascadeEngine.FormatFreq(fMax)} ({ts.Points.Count} pts)");
            DrawerS2pPreviewMeta.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }
        DrawerS2pPreviewHost.Visibility = Visibility.Visible;
    }

    private void UpdateQuickReplaceButton(LibraryEntry? entry)
    {
        bool hasStage = _app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count;
        bool canReplace = entry != null && hasStage;
        QuickReplaceBtn.IsEnabled = canReplace;
        if (hasStage)
        {
            var cur = _app.Project.Stages[_app.SelectedStageIndex];
            string lbl = Pick($"替换 S{_app.SelectedStageIndex + 1}", $"Replace S{_app.SelectedStageIndex + 1}");
            if (!Equals(QuickReplaceBtn.Content, lbl)) QuickReplaceBtn.Content = lbl;
            if (entry != null)
            {
                double dG = entry.Stage.GainDb - cur.GainDb;
                double dNf = entry.Stage.NfDb - cur.NfDb;
                QuickReplaceBtn.ToolTip = Pick(
                    $"一键用 {entry.Stage.PartNumber} 替换 S{_app.SelectedStageIndex + 1} ({cur.Name})\nΔGain {dG:+0.0;-0.0;0.0} dB · ΔNF {dNf:+0.0;-0.0;0.0} dB{(entry.DefaultS2pAsset != null ? " · 自动挂载默认 S2P" : "")}",
                    $"Replace S{_app.SelectedStageIndex + 1} ({cur.Name}) with {entry.Stage.PartNumber}\nΔGain {dG:+0.0;-0.0;0.0} dB · ΔNF {dNf:+0.0;-0.0;0.0} dB{(entry.DefaultS2pAsset != null ? " · auto-attaches default S2P" : "")}");
            }
            else
            {
                QuickReplaceBtn.ToolTip = Loc.Get("Lib.Drawer.ReplaceTip");
            }
        }
        else
        {
            QuickReplaceBtn.Content = Loc.Get("Lib.QuickReplace");
            QuickReplaceBtn.ToolTip = Pick("当前链路无选中级", "No active stage selected in chain");
        }
    }

    private void MatchActiveStage_Click(object sender, RoutedEventArgs e)
    {
        if (_app.SelectedStageIndex < 0 || _app.SelectedStageIndex >= _app.Project.Stages.Count) return;
        var st = _app.Project.Stages[_app.SelectedStageIndex];
        double? opFreq = ResolveActiveStageOperatingFreqMhz();

        _syncingKindChecks = true;
        _selectedKinds.Clear();
        _selectedKinds.Add(st.Kind);
        foreach (var h in _kindRows)
            h.Check.IsChecked = h.Kind == st.Kind;
        _syncingKindChecks = false;

        _query.FreqFilter = LibraryFreqFilter.All;
        _query.CoverFreqMhz = opFreq is double f && f > 0.0 ? Math.Round(f, 3) : null;
        ApplyQueryAndRefresh();
    }

    private void ApplyCustomFreqCover_Click(object sender, RoutedEventArgs e) => ApplyCustomFreqCover();

    private void CustomFreqCoverBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyCustomFreqCover(); e.Handled = true; }
    }

    private void ApplyCustomFreqCover()
    {
        if (double.TryParse(CustomFreqCoverBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double f) && double.IsFinite(f) && f > 0.0)
        {
            _query.FreqFilter = LibraryFreqFilter.All;
            _query.CoverFreqMhz = f;
            FreqFilterPopup.IsOpen = false;
            ApplyQueryAndRefresh();
        }
    }

    private void ApplyCustomMinGain_Click(object sender, RoutedEventArgs e) => ApplyCustomMinGain();

    private void CustomMinGainBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyCustomMinGain(); e.Handled = true; }
    }

    private void ApplyCustomMinGain()
    {
        if (double.TryParse(CustomMinGainBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double g) && double.IsFinite(g))
        {
            _query.MinGainDb = g;
            _query.MaxGainDb = null;
            GainFilterPopup.IsOpen = false;
            ApplyQueryAndRefresh();
        }
    }

    private void ApplyCustomMaxNf_Click(object sender, RoutedEventArgs e) => ApplyCustomMaxNf();

    private void CustomMaxNfBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyCustomMaxNf(); e.Handled = true; }
    }

    private void ApplyCustomMaxNf()
    {
        if (double.TryParse(CustomMaxNfBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double nf) && double.IsFinite(nf) && nf >= 0.0)
        {
            _query.MaxNfDb = nf;
            NfFilterPopup.IsOpen = false;
            ApplyQueryAndRefresh();
        }
    }

    private void ApplyCustomMinOip3_Click(object sender, RoutedEventArgs e) => ApplyCustomMinOip3();

    private void CustomMinOip3Box_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { ApplyCustomMinOip3(); e.Handled = true; }
    }

    private void ApplyCustomMinOip3()
    {
        if (double.TryParse(CustomMinOip3Box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double o3) && double.IsFinite(o3))
        {
            _query.MinOip3Dbm = o3;
            Oip3FilterPopup.IsOpen = false;
            ApplyQueryAndRefresh();
        }
    }
}
