using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

/// <summary>
/// Selected-part bottom link bar + collapsible right detail/asset drawer (PDF / S2P / Matching files),
/// layered Esc handling, and responsive drawer/calculator layout.
/// </summary>
public partial class LibraryToolsView
{
    public event Action? CloseDrawerRequested;
    private string? _drawerLoadedEntryId;
    private string _drawerLastSavedNotes = "";

    private void CloseGlobalDrawer_Click(object sender, RoutedEventArgs e) => CloseDrawerRequested?.Invoke();

    /// <summary>
    /// Layered Esc inside the global drawer (R2-P1-29):
    /// 1. Open filter popups / context menus -> 2. Docked detail drawer -> 3. Non-empty search box -> 4. Return false so host closes overlay.
    /// </summary>
    public bool HandleEscapeKey()
    {
        Popup[] popups = [PartSortPopup, KindFilterPopup, FreqFilterPopup, GainFilterPopup, NfFilterPopup, Oip3FilterPopup, AssetFilterPopup];
        foreach (var p in popups)
        {
            if (p.IsOpen) { p.IsOpen = false; return true; }
        }
        if (ExportMenuBtn.ContextMenu?.IsOpen == true) { ExportMenuBtn.ContextMenu.IsOpen = false; return true; }
        if (MoreEntryBtn.ContextMenu?.IsOpen == true) { MoreEntryBtn.ContextMenu.IsOpen = false; return true; }
        if (_drawerOpen && DetailDrawerBorder.Visibility == Visibility.Visible)
        {
            _drawerOpen = false;
            UpdateSelectedBarAndDrawer();
            return true;
        }
        if (!string.IsNullOrEmpty(LibSearchBox.Text))
        {
            LibSearchBox.Text = "";
            return true;
        }
        return false;
    }

    private void UpdateSearchPlaceholder()
    {
        bool hasText = !string.IsNullOrEmpty(LibSearchBox.Text);
        LibSearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        LibSearchClearBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LibSearchClear_Click(object sender, RoutedEventArgs e)
    {
        LibSearchBox.Text = "";
        LibSearchBox.Focus();
    }

    private void MoreEntryBtn_Click(object sender, RoutedEventArgs e)
    {
        if (MoreEntryBtn.ContextMenu != null)
        {
            MoreEntryBtn.ContextMenu.PlacementTarget = MoreEntryBtn;
            MoreEntryBtn.ContextMenu.Placement = PlacementMode.Top;
            MoreEntryBtn.ContextMenu.IsOpen = true;
        }
    }

    private void UpdateResponsiveLayout()
    {
        bool drawerVisible = _drawerOpen && GetSelectedEntry() != null;
        if (LibVendorCol != null && LibVendorGapCol != null && LibVendorSidebar != null)
        {
            bool hideVendor = drawerVisible && ActualWidth > 200 && ActualWidth < 860.0;
            LibVendorSidebar.Visibility = hideVendor ? Visibility.Collapsed : Visibility.Visible;
            LibVendorCol.Width = new GridLength(hideVendor ? 0 : 168);
            LibVendorGapCol.Width = new GridLength(hideVendor ? 0 : 10);
        }
        if (drawerVisible && ActualWidth > 200)
            LibDrawerCol.Width = new GridLength(Math.Clamp(ActualWidth * 0.36, 260.0, 340.0));
    }

    private void UpdateSelectedBarAndDrawer()
    {
        var entry = GetSelectedEntry();
        int shown = _rows.Count;
        int totalMatch = _lastResult?.TotalMatchingSelectedVendor ?? shown;
        string countStr = totalMatch > shown
            ? Pick($"显示 {shown}/{totalMatch} 款", $"Showing {shown}/{totalMatch}")
            : Pick($"共 {shown} 款", $"{shown} parts");

        LibEmptyStatePanel.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool hasSel = entry != null;
        EditEntryBtn.IsEnabled = hasSel;
        MoreEntryBtn.IsEnabled = hasSel;
        QuickPdfBtn.IsEnabled = hasSel;
        QuickS2pBtn.IsEnabled = hasSel;
        ToggleDrawerBtn.IsEnabled = hasSel;
        UpdateQuickReplaceButton(entry);
        MatchActiveStageBtn.IsEnabled = _app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count;

        var activePill = (Style)FindResource("ActivePillButton");
        var miniPill = (Style)FindResource("MiniPillButton");
        string drawerLabel = _drawerOpen ? Loc.Get("Lib.ToggleDrawerClose") : Loc.Get("Lib.ToggleDrawerOpen");
        if (!Equals(ToggleDrawerBtn.Content, drawerLabel)) ToggleDrawerBtn.Content = drawerLabel;
        var drawerStyle = _drawerOpen ? activePill : miniPill;
        if (!ReferenceEquals(ToggleDrawerBtn.Style, drawerStyle)) ToggleDrawerBtn.Style = drawerStyle;

        if (entry == null)
        {
            _drawerLoadedEntryId = null;
            _drawerLastSavedNotes = "";
            SelectedSummaryText.Text = countStr;
            QuickPdfBtn.Content = Loc.Get("Lib.QuickPdf");
            if (!ReferenceEquals(QuickPdfBtn.Style, miniPill)) QuickPdfBtn.Style = miniPill;
            QuickS2pBtn.Content = Loc.Get("Lib.QuickS2p");
            if (!ReferenceEquals(QuickS2pBtn.Style, miniPill)) QuickS2pBtn.Style = miniPill;
            QuickPdfBtn.Visibility = Visibility.Visible;
            QuickS2pBtn.Visibility = Visibility.Visible;
            ToggleDrawerBtn.Visibility = Visibility.Visible;
            DetailDrawerBorder.Visibility = Visibility.Collapsed;
            LibDrawerGapCol.Width = new GridLength(0);
            LibDrawerCol.Width = new GridLength(0);
            UpdateResponsiveLayout();
            return;
        }

        SelectedSummaryText.Text =
            $"{entry.Stage.PartNumber} ({entry.Vendor})  ·  VSWR {entry.Stage.VswrIn:0.##}/{entry.Stage.VswrOut:0.##}  ·  {countStr}";

        if (entry.DatasheetAsset is { } pdf)
        {
            string openPdf = Loc.Get("Lib.QuickPdf");
            if (!Equals(QuickPdfBtn.Content, openPdf)) QuickPdfBtn.Content = openPdf;
            if (!ReferenceEquals(QuickPdfBtn.Style, activePill)) QuickPdfBtn.Style = activePill;
            QuickPdfBtn.ToolTip = pdf.FileName;
        }
        else
        {
            string bindPdf = Loc.Get("Lib.Drawer.BindPdf");
            if (!Equals(QuickPdfBtn.Content, bindPdf)) QuickPdfBtn.Content = bindPdf;
            if (!ReferenceEquals(QuickPdfBtn.Style, miniPill)) QuickPdfBtn.Style = miniPill;
            QuickPdfBtn.ToolTip = Pick("选择本地规格书 PDF 归档并关联到此器件", "Select a local datasheet PDF to archive and link to this component");
        }

        if (entry.DefaultS2pAsset is { } s2p)
        {
            string s2pLabel = entry.S2pCount > 1 ? $"{Loc.Get("Lib.QuickS2p")} ({entry.S2pCount})" : Loc.Get("Lib.QuickS2p");
            if (!Equals(QuickS2pBtn.Content, s2pLabel)) QuickS2pBtn.Content = s2pLabel;
            if (!ReferenceEquals(QuickS2pBtn.Style, activePill)) QuickS2pBtn.Style = activePill;
            QuickS2pBtn.ToolTip = s2p.FileName;
        }
        else
        {
            string bindS2p = Loc.Get("Lib.Drawer.BindS2p");
            if (!Equals(QuickS2pBtn.Content, bindS2p)) QuickS2pBtn.Content = bindS2p;
            if (!ReferenceEquals(QuickS2pBtn.Style, miniPill)) QuickS2pBtn.Style = miniPill;
            QuickS2pBtn.ToolTip = Pick("选择本地 .s2p 实测文件归档并设为默认模型", "Select a local measured .s2p file to archive and set as default");
        }

        // When right detail drawer is docked open, hide duplicate PDF/S2P/Drawer/Replace buttons in table footer
        var quickVis = _drawerOpen && hasSel ? Visibility.Collapsed : Visibility.Visible;
        QuickInsertBtn.Visibility = quickVis;
        QuickInsertBtn.IsEnabled = hasSel;
        QuickReplaceBtn.Visibility = quickVis;
        QuickPdfBtn.Visibility = quickVis;
        QuickS2pBtn.Visibility = quickVis;
        ToggleDrawerBtn.Visibility = quickVis;
        QuickActionsDivider.Visibility = quickVis;

        DetailDrawerBorder.Visibility = _drawerOpen ? Visibility.Visible : Visibility.Collapsed;
        LibDrawerGapCol.Width = new GridLength(_drawerOpen ? 10 : 0);
        double adaptiveDrawerW = ActualWidth > 200 ? Math.Clamp(ActualWidth * 0.36, 260.0, 340.0) : 308.0;
        LibDrawerCol.Width = new GridLength(_drawerOpen ? adaptiveDrawerW : 0);
        UpdateResponsiveLayout();
        if (_drawerOpen)
            PopulateDrawer(entry);
    }

    public void FocusSearchBox()
    {
        LibSearchBox.Focus();
        LibSearchBox.SelectAll();
    }

    private void LibraryRoot_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control
            && e.Key == System.Windows.Input.Key.F)
        {
            FocusSearchBox();
            e.Handled = true;
        }
    }

    private void DrawerInsertToChain_Click(object s, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        int insertPos = _app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count
            ? _app.SelectedStageIndex + 1
            : _app.Project.Stages.Count;
        _app.InsertStageFromLibrary(entry, insertPos);
    }

    private void DrawerReplaceStage_Click(object s, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null || _app.SelectedStageIndex < 0 || _app.SelectedStageIndex >= _app.Project.Stages.Count) return;
        _app.ReplaceStageFromLibrary(_app.SelectedStageIndex, entry);
    }

    private void PopulateDrawer(LibraryEntry entry)
    {
        var st = entry.Stage;
        string locName = PresetTextLocalizer.Localize(st.Name);
        string locNotes = PresetTextLocalizer.Localize(entry.Notes);
        DrawerPartTitle.Text = st.PartNumber;
        DrawerSubMeta.Text = $"{entry.Vendor} · {locName} · {st.Kind.DisplayName()} · {entry.FreqRange}";
        DrawerNotesText.Text = string.IsNullOrWhiteSpace(locNotes) ? "" : locNotes;
        DrawerNotesText.Visibility = string.IsNullOrWhiteSpace(locNotes) ? Visibility.Collapsed : Visibility.Visible;

        bool hasSelectedStage = _app.SelectedStageIndex >= 0 && _app.SelectedStageIndex < _app.Project.Stages.Count;
        DrawerReplaceBtn.IsEnabled = hasSelectedStage;
        if (hasSelectedStage)
        {
            var selStage = _app.Project.Stages[_app.SelectedStageIndex];
            DrawerReplaceBtn.Content = Pick($"替换 S{_app.SelectedStageIndex + 1}", $"Replace S{_app.SelectedStageIndex + 1}");
            DrawerReplaceBtn.ToolTip = Pick(
                $"用 {st.PartNumber} 替换链路中当前选中级 S{_app.SelectedStageIndex + 1} · {selStage.Name}",
                $"Replace active stage S{_app.SelectedStageIndex + 1} · {selStage.Name} with {st.PartNumber}");
        }
        else
        {
            DrawerReplaceBtn.Content = Loc.Get("Lib.Drawer.ReplaceStage");
            DrawerReplaceBtn.ToolTip = Pick("当前链路为空，请先点击「插入到链路」", "Chain is empty; click Insert to Chain first");
        }

        // R2-P1-30: Single-column key-value list (Label left | Tabular Value right) so long specs NEVER truncate
        DrawerParamsGrid.Children.Clear();
        DrawerParamsGrid.RowDefinitions.Clear();
        DrawerParamsGrid.ColumnDefinitions.Clear();
        DrawerParamsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        DrawerParamsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        double dcW = st.DcVoltageV > 0 && st.DcCurrentMa > 0 ? st.DcVoltageV * st.DcCurrentMa * 1e-3 : 0.0;
        string dcText = dcW > 0 ? $"{st.DcVoltageV:0.#} V / {st.DcCurrentMa:0} mA ({dcW:0.00} W)" : Pick("无源 (0 W)", "Passive (0 W)");
        (string Key, string Val)[] kvRows =
        [
            (st.Kind.IsPassive() ? Pick("插损 IL", "IL") : Pick("增益 Gain", "Gain"), $"{st.GainDb:+0.##;-0.##;0.0} dB"),
            (Pick("噪声系数 NF", "Noise Fig"), $"{st.NfDb:0.##} dB"),
            (Pick("三阶截点 OIP3", "OIP3"), st.Oip3Dbm.HasValue ? $"{CascadeEngine.FormatOpt(st.Oip3Dbm)} dBm" : "—"),
            (Pick("输出压缩 OP1dB", "OP1dB"), st.Op1dbDbm.HasValue ? $"{CascadeEngine.FormatOpt(st.Op1dbDbm)} dBm" : "—"),
            (Pick("二阶截点 OIP2", "OIP2"), st.Oip2Dbm.HasValue ? $"{CascadeEngine.FormatOpt(st.Oip2Dbm)} dBm" : "—"),
            (Pick("驻波 VSWR (入/出)", "VSWR (In/Out)"), $"{st.VswrIn:0.##} / {st.VswrOut:0.##}"),
            (Pick("最大耐受 Pin", "Max Pin"), st.MaxPinDbm.HasValue ? $"{st.MaxPinDbm.Value:0.#} dBm" : "—"),
            (Pick("供电功耗 DC", "DC Power"), dcText),
            (Pick("工艺容差 (±G / ±NF)", "Tol (±G / ±NF)"), $"{st.GainTolDb:0.##} / {st.NfTolDb:0.##} dB"),
            (Pick("来源包", "Pack"), string.IsNullOrWhiteSpace(entry.PackName) ? Pick("自定义", "Custom") : PresetTextLocalizer.Localize(entry.PackName))
        ];

        for (int r = 0; r < kvRows.Length; r++)
        {
            DrawerParamsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var rowHost = new Border
            {
                BorderThickness = r > 0 ? new Thickness(0, 1, 0, 0) : new Thickness(0),
                Padding = new Thickness(0, 4, 0, 4)
            };
            rowHost.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            var rowDock = new DockPanel();
            var valTb = new TextBlock
            {
                Text = kvRows[r].Val,
                FontSize = 12.0,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = kvRows[r].Val,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Typography.SetNumeralAlignment(valTb, FontNumeralAlignment.Tabular);
            valTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            DockPanel.SetDock(valTb, Dock.Right);
            rowDock.Children.Add(valTb);

            var keyTb = new TextBlock
            {
                Text = kvRows[r].Key,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            keyTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            rowDock.Children.Add(keyTb);

            rowHost.Child = rowDock;
            Grid.SetRow(rowHost, r);
            Grid.SetColumnSpan(rowHost, 2);
            DrawerParamsGrid.Children.Add(rowHost);
        }

        // PDF list
        PopulateAssetList(DrawerPdfList, entry, LibraryAssetKind.DatasheetPdf, Pick("未绑定规格书 PDF", "No datasheet PDF linked"));
        // S2P list + mini vector preview
        UpdateDrawerS2pPreview(entry);
        PopulateAssetList(DrawerS2pList, entry, LibraryAssetKind.S2p, Pick("未绑定实测 .s2p", "No measured .s2p linked"));
        // Matching notes & files (preserve unsaved draft when refreshing the same entry)
        string savedNotes = PresetTextLocalizer.Localize(entry.MatchingNotes ?? "");
        if (_drawerLoadedEntryId != entry.Id)
        {
            _drawerLoadedEntryId = entry.Id;
            _drawerLastSavedNotes = savedNotes;
            DrawerMatchNotesBox.Text = savedNotes;
        }
        else if (!DrawerMatchNotesBox.IsKeyboardFocused && DrawerMatchNotesBox.Text == _drawerLastSavedNotes)
        {
            _drawerLastSavedNotes = savedNotes;
            DrawerMatchNotesBox.Text = savedNotes;
        }
        else if (savedNotes != _drawerLastSavedNotes && !DrawerMatchNotesBox.IsKeyboardFocused)
        {
            // External edit (e.g. LibraryEntryEditorDialog) updated notes while box was not focused
            _drawerLastSavedNotes = savedNotes;
            DrawerMatchNotesBox.Text = savedNotes;
        }
        PopulateAssetList(DrawerMatchFilesList, entry, LibraryAssetKind.MatchingFile, Pick("未关联匹配文件", "No matching files linked"));
    }

    private void PopulateAssetList(StackPanel host, LibraryEntry entry, LibraryAssetKind kind, string emptyText)
    {
        host.Children.Clear();
        var items = entry.Assets.Where(a => a.Kind == kind).ToList();
        if (items.Count == 0)
        {
            var emptyTb = new TextBlock
            {
                Text = emptyText,
                FontSize = 12.0,
                Margin = new Thickness(2, 2, 0, 2)
            };
            emptyTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            host.Children.Add(emptyTb);
            return;
        }

        var compactPill = (Style)FindResource("CompactPillButton");
        var compactActive = (Style)FindResource("CompactActivePillButton");

        foreach (var asset in items)
        {
            var aCopy = asset;
            var rowBorder = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 5, 6, 5),
                Margin = new Thickness(0, 0, 0, 4)
            };
            rowBorder.SetResourceReference(Border.BackgroundProperty, "GlassCardBrush");
            rowBorder.SetResourceReference(Border.BorderBrushProperty, aCopy.IsDefault && kind == LibraryAssetKind.S2p ? "AccentBorderBrush" : "HairlineBrush");
            var dp = new DockPanel();
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(btns, Dock.Right);

            if (kind == LibraryAssetKind.S2p && !aCopy.IsDefault)
            {
                var defBtn = new Button { Content = Pick("设默认", "Set Default"), Style = compactPill, Margin = new Thickness(0, 0, 4, 0) };
                defBtn.Click += (_, _) =>
                {
                    _app.Library.SetDefaultAsset(entry.Id, aCopy.Id, LibraryAssetKind.S2p);
                    _app.StatusMessage = Pick($"已将 {aCopy.FileName} 设为 {entry.Stage.PartNumber} 默认 S2P", $"Set {aCopy.FileName} as default S2P for {entry.Stage.PartNumber}.");
                    _app.Notify();
                };
                btns.Children.Add(defBtn);
            }

            var openBtn = new Button { Content = Pick("打开", "Open"), Style = compactActive, Margin = new Thickness(0, 0, 4, 0) };
            openBtn.Click += (_, _) => OpenAssetInShell(aCopy);
            btns.Children.Add(openBtn);

            var delBtn = new Button { Content = "×", Style = compactPill, Width = 24, Padding = new Thickness(0), ToolTip = Pick("解除绑定", "Unlink file") };
            delBtn.SetResourceReference(Control.ForegroundProperty, "DangerTextBrush");
            delBtn.Click += (_, _) =>
            {
                _app.Library.RemoveAsset(aCopy.Id);
                _app.StatusMessage = Pick($"已解除绑定：{aCopy.FileName}", $"Unlinked: {aCopy.FileName}");
                _app.Notify();
            };
            btns.Children.Add(delBtn);

            dp.Children.Add(btns);

            string tag = kind == LibraryAssetKind.S2p && aCopy.IsDefault ? Pick(" [默认]", " [Default]") : "";
            var fileTb = new TextBlock
            {
                Text = $"{aCopy.FileName}{tag}",
                FontSize = 12.0,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = aCopy.RelativePath,
                Margin = new Thickness(0, 0, 6, 0)
            };
            fileTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            dp.Children.Add(fileTb);

            rowBorder.Child = dp;
            host.Children.Add(rowBorder);
        }
    }

    private void OpenAssetInShell(LibraryAsset? asset)
    {
        if (asset == null) return;
        string? fullPath = _app.Library.ResolveAssetFullPath(asset);
        if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
        {
            ModernMessageDialog.Show(Window.GetWindow(this), Pick($"找不到归档文件：{asset.RelativePath}", $"Archived file not found: {asset.RelativePath}"), Pick("打开附件", "Open Attachment"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!asset.Kind.IsAllowedExtension(fullPath))
        {
            ModernMessageDialog.Show(Window.GetWindow(this),
                Pick($"出于安全原因，已阻止打开不支持的附件类型：{Path.GetFileName(fullPath)}",
                     $"Blocked opening unsupported attachment type for safety: {Path.GetFileName(fullPath)}"),
                Pick("打开附件", "Open Attachment"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ModernMessageDialog.Show(Window.GetWindow(this), Pick($"无法打开文件：{ex.Message}", $"Could not open file: {ex.Message}"), Pick("打开附件", "Open Attachment"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BindAssetDialog(LibraryEntry entry, LibraryAssetKind kind, string title, string filter, string initialDir)
    {
        var dlg = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            InitialDirectory = initialDir
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            try
            {
                var asset = _app.Library.AttachAssetFile(entry.Id, kind, dlg.FileName, makeDefault: true);
                _app.StatusMessage = Pick($"已归档并绑定：{asset.FileName}", $"Archived & linked: {asset.FileName}");
                _app.Notify();
            }
            catch (Exception ex)
            {
                ModernMessageDialog.Show(Window.GetWindow(this), Pick($"绑定失败：{ex.Message}", $"Attach failed: {ex.Message}"), title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void ToggleDrawer_Click(object s, RoutedEventArgs e)
    {
        if (GetSelectedEntry() == null) return;
        _drawerOpen = !_drawerOpen;
        UpdateSelectedBarAndDrawer();
    }

    private void OpenDrawer_Click(object s, RoutedEventArgs e)
    {
        if (GetSelectedEntry() == null) return;
        _drawerOpen = true;
        UpdateSelectedBarAndDrawer();
    }

    private void CloseDrawer_Click(object s, RoutedEventArgs e)
    {
        _drawerOpen = false;
        UpdateSelectedBarAndDrawer();
    }

    private void QuickOpenPdf_Click(object s, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        if (entry.DatasheetAsset is { } pdf)
            OpenAssetInShell(pdf);
        else
            BindPdf_Click(s, e);
    }

    private void QuickOpenS2p_Click(object s, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        if (entry.DefaultS2pAsset is { } s2p)
            OpenAssetInShell(s2p);
        else
            BindS2p_Click(s, e);
    }

    private void BindPdf_Click(object s, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        BindAssetDialog(entry, LibraryAssetKind.DatasheetPdf, Pick($"为 {entry.Stage.PartNumber} 绑定规格书 PDF", $"Link Datasheet PDF for {entry.Stage.PartNumber}"),
            Pick("PDF 文档 (*.pdf)|*.pdf|所有文件 (*.*)|*.*", "PDF Files (*.pdf)|*.pdf|All Files (*.*)|*.*"), WorkspacePaths.LibraryAssetSubDir("datasheets"));
    }

    private void BindS2p_Click(object s, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        BindAssetDialog(entry, LibraryAssetKind.S2p, Pick($"为 {entry.Stage.PartNumber} 绑定实测 S2P", $"Link Measured S2P for {entry.Stage.PartNumber}"),
            Pick("Touchstone S2P (*.s2p)|*.s2p|所有文件 (*.*)|*.*", "Touchstone S2P (*.s2p)|*.s2p|All Files (*.*)|*.*"), WorkspacePaths.EnsureSampleS2pFiles());
    }

    private void BindMatchingFile_Click(object s, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        BindAssetDialog(entry, LibraryAssetKind.MatchingFile, Pick($"为 {entry.Stage.PartNumber} 关联阻抗匹配文件", $"Attach Matching File for {entry.Stage.PartNumber}"),
            Pick("所有支持文件 (*.s2p;*.pdf;*.png;*.jpg;*.txt;*.csv)|*.s2p;*.pdf;*.png;*.jpg;*.txt;*.csv|所有文件 (*.*)|*.*", "Supported Files (*.s2p;*.pdf;*.png;*.jpg;*.txt;*.csv)|*.s2p;*.pdf;*.png;*.jpg;*.txt;*.csv|All Files (*.*)|*.*"),
            WorkspacePaths.LibraryAssetSubDir("matching"));
    }

    private void SaveMatchingNotes_Click(object s, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        string trimmed = DrawerMatchNotesBox.Text.Trim();
        _drawerLastSavedNotes = trimmed;
        DrawerMatchNotesBox.Text = trimmed;
        _app.Library.UpdateMatchingNotes(entry.Id, trimmed);
        _app.StatusMessage = Pick($"已保存 {entry.Stage.PartNumber} 的阻抗匹配说明", $"Saved matching notes for {entry.Stage.PartNumber}.");
        _app.Notify();
    }
}
