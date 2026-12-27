using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;

namespace RFPlanner.App.Views;

public partial class ComponentPickerDialog : Window
{
    private const int KindColumnIndex = 3;

    private readonly AppController _app;
    private readonly StageKind? _targetKind;
    private readonly string _currentPartNumber;
    private string? _selectedVendor; // null = All vendors
    private bool _ready;
    private readonly DispatcherTimer _searchDebounceTimer;

    // SQLite-backed + pre-allocated fixed-slot virtual table: instant even at 10,000+ parts!
    private readonly List<VendorButtonHandle> _vendorButtons = new();
    private List<PickerRowVm> _rows = new();
    private string _lastVendorOrderSig = "";

    public LibraryEntry? SelectedEntry { get; private set; }

    private sealed class VendorButtonHandle
    {
        public string? VendorKey { get; init; }
        public required Button Button { get; init; }
        public required TextBlock CountText { get; init; }
    }

    private sealed class PickerRowVm : IFastTableRow
    {
        public required LibraryEntry Entry { get; init; }
        public string Vendor { get; init; } = "";
        public string PartNumber { get; init; } = "";
        public string Name { get; init; } = "";
        public string KindLabel { get; init; } = "";
        public string FreqRange { get; init; } = "";
        public string Gain { get; init; } = "";
        public string Nf { get; init; } = "";
        public string Oip3 { get; init; } = "";
        public string Op1db { get; init; } = "";
        public string AssetSummary { get; init; } = "";
        public string Notes { get; init; } = "";

        public string GetCellText(int col) => col switch
        {
            0 => Vendor,
            1 => PartNumber,
            2 => Name,
            3 => KindLabel,
            4 => FreqRange,
            5 => Gain,
            6 => Nf,
            7 => Oip3,
            8 => Op1db,
            9 => AssetSummary,
            10 => Notes,
            _ => ""
        };

        public static PickerRowVm From(LibraryEntry e)
        {
            var tags = new List<string>(3);
            if (e.S2pCount > 0) tags.Add(e.S2pCount > 1 ? $"S2P×{e.S2pCount}" : "S2P");
            if (e.HasPdf) tags.Add("PDF");
            if (e.HasMatching) tags.Add(Loc.Get("Picker.Asset.Matching"));
            return new PickerRowVm
            {
                Entry = e,
                Vendor = string.IsNullOrWhiteSpace(e.Vendor) ? "Custom" : e.Vendor,
                PartNumber = e.Stage.PartNumber,
                Name = PresetTextLocalizer.Localize(e.Stage.Name),
                KindLabel = e.Stage.Kind.DisplayName(),
                FreqRange = e.FreqRange,
                Gain = $"{e.Stage.GainDb:+0.0;-0.0;0.0}",
                Nf = $"{e.Stage.NfDb:F1}",
                Oip3 = CascadeEngine.FormatOpt(e.Stage.Oip3Dbm),
                Op1db = CascadeEngine.FormatOpt(e.Stage.Op1dbDbm),
                AssetSummary = tags.Count > 0 ? string.Join(" · ", tags) : "—",
                Notes = PresetTextLocalizer.Localize(e.Notes)
            };
        }
    }

    public ComponentPickerDialog(AppController app, StageKind? targetKind = null, string currentPartNumber = "", string? customTitle = null)
    {
        _app = app;
        _targetKind = targetKind;
        _currentPartNumber = currentPartNumber;

        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            if (_ready) RefreshList();
        };
        InitializeComponent();
        Closed += (_, _) => _searchDebounceTimer.Stop();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0)
            {
                if (ConfirmBtn.IsEnabled) ConfirmBtn_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape && !string.IsNullOrEmpty(SearchBox.Text))
            {
                SearchBox.Text = "";
                e.Handled = true;
            }
        };
        InitPickerTable();
        MicaBackdropHelper.ApplyModernDialogChrome(this);
        if (targetKind.HasValue)
        {
            HeaderTitleText.Text = customTitle ?? Loc.Format("Picker.TitleWithKind", targetKind.Value.DisplayName());
            SameKindOnlyCheck.Content = Loc.Format("Picker.SameKindFmt", targetKind.Value.DisplayName());
            SameKindOnlyCheck.IsChecked = true;
            SameKindOnlyCheck.Visibility = Visibility.Visible;
        }
        else
        {
            HeaderTitleText.Text = customTitle ?? Loc.Get("Picker.TitleInsert");
            SameKindOnlyCheck.IsChecked = false;
            SameKindOnlyCheck.Visibility = Visibility.Collapsed;
        }
        _ready = true;
        RefreshList(preserveSelection: true);
    }

    private void InitPickerTable()
    {
        PickerTable.ConfigureColumns(
        [
            new FastTableColumn { HeaderText = Loc.Get("Picker.Col.Vendor"), Width = new GridLength(80), FontWeight = FontWeights.Bold },
            new FastTableColumn { HeaderText = Loc.Get("Picker.Col.Part"), Width = new GridLength(114), FontWeight = FontWeights.Bold },
            new FastTableColumn { HeaderText = Loc.Get("Picker.Col.Name"), Width = new GridLength(122) },
            new FastTableColumn { HeaderText = Loc.Get("Picker.Col.Type"), Width = new GridLength(86), Visible = false },
            new FastTableColumn { HeaderText = Loc.Get("Picker.Col.Band"), Width = new GridLength(84) },
            new FastTableColumn { HeaderText = "Gain(dB)", Width = new GridLength(64), FontWeight = FontWeights.Bold },
            new FastTableColumn { HeaderText = "NF(dB)", Width = new GridLength(54) },
            new FastTableColumn { HeaderText = "OIP3(dBm)", Width = new GridLength(78) },
            new FastTableColumn { HeaderText = "OP1dB(dBm)", Width = new GridLength(86) },
            new FastTableColumn { HeaderText = Loc.Get("Picker.Col.Assets"), Width = new GridLength(82), FontWeight = FontWeights.Bold, ForegroundResourceKey = "AccentTextBrush" },
            new FastTableColumn { HeaderText = Loc.Get("Picker.Col.Notes"), Width = new GridLength(1, GridUnitType.Star), MinWidth = 60 }
        ]);
        PickerTable.SelectionChanged += PickerTable_SelectionChanged;
        PickerTable.RowDoubleClicked += PickerTable_RowDoubleClicked;
    }

    private void UpdateVendorButtonStyles()
    {
        var activeStyle = (Style)FindResource("NavButtonActive");
        var normalStyle = (Style)FindResource("NavButton");

        foreach (var vh in _vendorButtons)
        {
            bool active = vh.VendorKey == null
                ? _selectedVendor == null
                : string.Equals(_selectedVendor, vh.VendorKey, StringComparison.OrdinalIgnoreCase);
            var targetStyle = active ? activeStyle : normalStyle;
            if (!ReferenceEquals(vh.Button.Style, targetStyle)) vh.Button.Style = targetStyle;
            vh.CountText.SetResourceReference(TextBlock.ForegroundProperty, active ? "AccentTextBrush" : "TextMutedBrush");
        }
    }

    private void RebuildVendorButtons(int totalCount, List<(string Vendor, int Count)> vendorCounts)
    {
        VendorListPanel.Children.Clear();
        _vendorButtons.Clear();

        var activeStyle = (Style)FindResource("NavButtonActive");
        var normalStyle = (Style)FindResource("NavButton");

        void AddVendorBtn(string label, int count, string? vendorKey)
        {
            bool active = vendorKey == null
                ? _selectedVendor == null
                : string.Equals(_selectedVendor, vendorKey, StringComparison.OrdinalIgnoreCase);

            var dp = new DockPanel { LastChildFill = true };
            var cntTb = new TextBlock
            {
                Text = count.ToString(),
                FontSize = 12.0,
                VerticalAlignment = VerticalAlignment.Center
            };
            cntTb.SetResourceReference(TextBlock.ForegroundProperty, active ? "AccentTextBrush" : "TextMutedBrush");
            DockPanel.SetDock(cntTb, Dock.Right);
            dp.Children.Add(cntTb);
            dp.Children.Add(new TextBlock
            {
                Text = label,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            var btn = new Button
            {
                Content = dp,
                Style = active ? activeStyle : normalStyle,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 6, 9, 6),
                FontSize = 12.0,
                Margin = new Thickness(0, 0, 0, 3)
            };
            btn.Click += (_, _) =>
            {
                bool same = vendorKey == null
                    ? _selectedVendor == null
                    : string.Equals(_selectedVendor, vendorKey, StringComparison.OrdinalIgnoreCase);
                if (same) return;
                _selectedVendor = vendorKey;
                UpdateVendorButtonStyles();
                RefreshList();
            };

            _vendorButtons.Add(new VendorButtonHandle { VendorKey = vendorKey, Button = btn, CountText = cntTb });
            VendorListPanel.Children.Add(btn);
        }

        AddVendorBtn(Loc.Get("Picker.AllVendors"), totalCount, null);
        foreach (var vc in vendorCounts)
            AddVendorBtn(vc.Vendor, vc.Count, vc.Vendor);
    }

    private void RefreshList(bool preserveSelection = false)
    {
        if (!_ready) return;

        bool onlySameKind = _targetKind.HasValue && SameKindOnlyCheck.IsChecked == true;
        PickerTable.SetColumnVisible(KindColumnIndex, !onlySameKind);

        var query = new LibraryQuery
        {
            Vendor = _selectedVendor,
            Kinds = onlySameKind ? new HashSet<StageKind> { _targetKind!.Value } : null,
            SearchText = (SearchBox.Text ?? "").Trim(),
            OnlyWithS2pScope = OnlyS2pCheck.IsChecked == true,
            Limit = 1500
        };
        var res = _app.Library.Query(query);

        // LibraryDatabase.Query already auto-falls back to all vendors when _selectedVendor has 0 matches;
        // sync local state without issuing a redundant duplicate SQLite query.
        if (_selectedVendor != null && !res.VendorCounts.Any(v => string.Equals(v.Vendor, _selectedVendor, StringComparison.OrdinalIgnoreCase)))
            _selectedVendor = null;

        string orderSig = string.Join("|", res.VendorCounts.Select(v => v.Vendor));
        if (_lastVendorOrderSig == orderSig && _vendorButtons.Count == res.VendorCounts.Count + 1)
        {
            _vendorButtons[0].CountText.Text = res.TotalMatchingAllVendors.ToString();
            for (int i = 0; i < res.VendorCounts.Count; i++)
                _vendorButtons[i + 1].CountText.Text = res.VendorCounts[i].Count.ToString();
            UpdateVendorButtonStyles();
        }
        else
        {
            _lastVendorOrderSig = orderSig;
            RebuildVendorButtons(res.TotalMatchingAllVendors, res.VendorCounts);
        }

        _rows = res.Items.Select(PickerRowVm.From).ToList();

        int targetIdx = -1;
        if (_rows.Count > 0)
        {
            int idx = preserveSelection && !string.IsNullOrWhiteSpace(_currentPartNumber)
                ? _rows.FindIndex(r => string.Equals(r.PartNumber, _currentPartNumber, StringComparison.OrdinalIgnoreCase))
                : 0;
            targetIdx = idx >= 0 ? idx : 0;
        }

        PickerTable.SetItems(_rows, selectedIndex: targetIdx, resetScroll: true);
        PickerEmptyStatePanel.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelectedSummary();
    }

    private void UpdateSelectedSummary()
    {
        if (PickerTable.SelectedItem is PickerRowVm row)
        {
            ConfirmBtn.IsEnabled = true;
            string s2pNote = row.Entry.DefaultS2pAsset != null ? Loc.Format("Picker.SelectedS2pNote", row.Entry.DefaultS2pAsset.FileName) : "";
            string oip3Txt = row.Oip3 == "—" ? "—" : $"{row.Oip3} dBm";
            SelectedSummaryText.Text = Loc.Format("Picker.SelectedSummary",
                row.Vendor, row.PartNumber, row.Name, row.FreqRange, row.Gain, row.Nf, oip3Txt, s2pNote);
            OpenPdfBtn.Visibility = row.Entry.HasPdf ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            ConfirmBtn.IsEnabled = false;
            OpenPdfBtn.Visibility = Visibility.Collapsed;
            SelectedSummaryText.Text = _rows.Count == 0 ? Loc.Get("Picker.EmptyText") : "";
        }
    }

    private void OpenPdfBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PickerTable.SelectedItem is not PickerRowVm row) return;
        string? full = _app.Library.ResolveAssetFullPath(row.Entry.DatasheetAsset);
        if (string.IsNullOrEmpty(full) || !File.Exists(full))
        {
            ModernMessageDialog.Show(this, Loc.Get("Picker.PdfMissing"), Loc.Get("Picker.OpenPdf"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!LibraryAssetKind.DatasheetPdf.IsAllowedExtension(full))
        {
            ModernMessageDialog.Show(this,
                AppLanguage.Pick($"出于安全原因，已阻止打开非 PDF 文件：{Path.GetFileName(full)}",
                                 $"Blocked opening non-PDF file for safety: {Path.GetFileName(full)}"),
                Loc.Get("Picker.OpenPdf"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try { Process.Start(new ProcessStartInfo(full) { UseShellExecute = true }); }
        catch (Exception ex) { ModernMessageDialog.Show(this, Loc.Format("Picker.PdfOpenFail", ex.Message), Loc.Get("Picker.OpenPdf"), MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void PickerTable_SelectionChanged(object? sender, EventArgs e) => UpdateSelectedSummary();

    private void PickerTable_RowDoubleClicked(object? sender, IFastTableRow row)
    {
        if (row is PickerRowVm vm)
        {
            SelectedEntry = vm.Entry;
            DialogResult = true;
            Close();
        }
    }

    private void ConfirmBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PickerTable.SelectedItem is PickerRowVm row)
        {
            SelectedEntry = row.Entry;
            DialogResult = true;
            Close();
        }
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        _searchDebounceTimer.Stop();
        RefreshList();
    }

    private void SearchBox_Changed(object sender, TextChangedEventArgs e)
    {
        bool hasText = !string.IsNullOrEmpty(SearchBox.Text);
        SearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        SearchClearBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded && SearchBox.IsKeyboardFocused)
        {
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
            return;
        }
        _searchDebounceTimer.Stop();
        RefreshList();
    }

    private void SearchClear_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        SearchBox.Focus();
    }

    private void ClearPickerFilters_Click(object sender, RoutedEventArgs e)
    {
        _selectedVendor = null;
        OnlyS2pCheck.IsChecked = false;
        if (_targetKind.HasValue) SameKindOnlyCheck.IsChecked = false;
        SearchBox.Text = "";
        RefreshList();
    }

    private void ImportLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.Get("Picker.ImportTitle"),
            Filter = Loc.Get("Picker.ImportFilter"),
            InitialDirectory = WorkspacePaths.LibraryDir()
        };
        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                var (added, updated) = _app.Library.ImportFromFile(dlg.FileName);
                _app.StatusMessage = Loc.Format("Picker.ImportStatus", added, updated);
                _app.Notify();
                RefreshList();
                ModernMessageDialog.Show(this, Loc.Format("Picker.ImportDone", added, updated), Loc.Get("Picker.ImportDialogTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ModernMessageDialog.Show(this, Loc.Format("Picker.ImportFail", ex.Message), Loc.Get("Picker.ImportDialogTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
