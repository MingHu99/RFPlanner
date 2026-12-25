using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RFPlanner.App.Controls;
using RFPlanner.App.Helpers;
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class LibraryToolsView : UserControl
{
    private static readonly (StageKind Kind, string Aliases)[] AllFilterKinds =
    [
        (StageKind.Amplifier,        "amp lna pa gain 放大 低噪 功放"),
        (StageKind.Filter,           "bpf lpf hpf bsf filter 滤波 带通 低通 高通 带阻"),
        (StageKind.SwitchFilterBank, "sfb bank filter 开关 滤波组 预选 通道"),
        (StageKind.Mixer,            "mix mixer 混频 变频"),
        (StageKind.Attenuator,       "att dsa pad 衰减 数控"),
        (StageKind.Equalizer,        "eq slope 均衡 斜率"),
        (StageKind.Switch,           "sw spdt sp4t 开关"),
        (StageKind.Splitter,         "div split wilkinson 功分 分配"),
        (StageKind.Coupler,          "cpl coupler 耦合 定向"),
        (StageKind.Limiter,          "lim limiter 限幅 保护"),
        (StageKind.Cable,            "cbl cable coax 电缆 传输线 线缆")
    ];

    private readonly AppController _app;
    private bool _showTools;
    private bool _ready;
    private bool _calcSyncing;
    private double _powerZ0 = 50.0;

    // Query filter state (SQLite-backed)
    private readonly LibraryQuery _query = new();
    private readonly HashSet<StageKind> _selectedKinds = new(AllFilterKinds.Select(x => x.Kind));
    private readonly List<KindRowHandle> _kindRows = new();
    private bool _syncingKindChecks;
    private bool _suppressSearchEvent;

    // Table header filter buttons (owned by LibraryTable header grid)
    private Button _hdrPartBtn = null!;
    private Button _hdrKindBtn = null!;
    private Button _hdrFreqBtn = null!;
    private Button _hdrGainBtn = null!;
    private Button _hdrNfBtn = null!;
    private Button _hdrOip3Btn = null!;
    private Button _hdrAssetBtn = null!;

    // Zero-teardown UI handles & fixed-slot virtualized rows
    private readonly List<VendorButtonHandle> _vendorButtons = new();
    private List<LibRowVm> _rows = new();
    private string _lastVendorOrderSig = "";
    private string _lastChipsSig = "";
    private long _lastSyncedRev = -1;
    private bool _queryDirty = true;
    private bool _drawerOpen;
    private string? _selectedEntryId;
    private LibraryQueryResult? _lastResult;
    private UiLanguage _lastLang = AppLanguage.Current;

    private sealed class VendorButtonHandle
    {
        public string? VendorKey { get; init; }
        public required Button Button { get; init; }
        public required TextBlock CountText { get; init; }
    }

    private sealed class KindRowHandle
    {
        public StageKind Kind { get; init; }
        public required string SearchHaystack { get; init; }
        public required DockPanel Row { get; init; }
        public required CheckBox Check { get; init; }
    }

    private sealed class LibRowVm : IFastTableRow
    {
        public required LibraryEntry Entry { get; init; }
        public string EntryId => Entry.Id;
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

        public static LibRowVm From(LibraryEntry e)
        {
            var tags = new List<string>(3);
            if (e.S2pCount > 0) tags.Add(e.S2pCount > 1 ? $"S2P×{e.S2pCount}" : "S2P");
            if (e.HasPdf) tags.Add("PDF");
            if (e.HasMatching) tags.Add(Pick("匹配", "Match"));
            return new LibRowVm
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

    public LibraryToolsView(AppController app, bool initialRefresh = true)
    {
        _app = app;
        InitializeComponent();
        InitLibraryTable();
        InitKindFilterCheckboxes();
        SizeChanged += (_, _) => UpdateResponsiveLayout();
        _ready = true;
        UpdateSearchPlaceholder();
        if (initialRefresh) Refresh();
        SyncPowerFromDbm(30.0, null);
        SyncMatchFromVswr(1.5, null);
        UpdateFsplFromFreqDist(10.0, 10.0, null);
        UpdateNoiseCalc();
        UpdateAttCalc();
        UpdateIm3Calc();
        UpdateFriisCalc();
        UpdateWaveSkinCalc();
    }

    private void InitLibraryTable()
    {
        var hdrStyle = (Style)FindResource("HeaderFilterButton");

        Button MakeHdr(string text, RoutedEventHandler onClick)
        {
            var btn = new Button { Content = text, Style = hdrStyle };
            btn.Click += onClick;
            return btn;
        }

        _hdrPartBtn = MakeHdr(Pick("型号 ▾", "Part ▾"), HdrPartBtn_Click);
        _hdrKindBtn = MakeHdr(Pick("类型 ▾", "Type ▾"), HdrKindBtn_Click);
        _hdrFreqBtn = MakeHdr(Pick("频段 ▾", "Band ▾"), HdrFreqBtn_Click);
        _hdrGainBtn = MakeHdr("Gain(dB) ▾", HdrGainBtn_Click);
        _hdrNfBtn = MakeHdr("NF(dB) ▾", HdrNfBtn_Click);
        _hdrOip3Btn = MakeHdr("OIP3(dBm) ▾", HdrOip3Btn_Click);
        _hdrAssetBtn = MakeHdr(Pick("附件 ▾", "Files ▾"), HdrAssetBtn_Click);

        UiHelpers.AttachPopupToggleGuard(PartSortPopup, _hdrPartBtn);
        UiHelpers.AttachPopupToggleGuard(KindFilterPopup, _hdrKindBtn);
        UiHelpers.AttachPopupToggleGuard(FreqFilterPopup, _hdrFreqBtn);
        UiHelpers.AttachPopupToggleGuard(GainFilterPopup, _hdrGainBtn);
        UiHelpers.AttachPopupToggleGuard(NfFilterPopup, _hdrNfBtn);
        UiHelpers.AttachPopupToggleGuard(Oip3FilterPopup, _hdrOip3Btn);
        UiHelpers.AttachPopupToggleGuard(AssetFilterPopup, _hdrAssetBtn);

        LibraryTable.RowContextMenu = (ContextMenu)FindResource("LibRowContextMenu");
        ConfigureLibraryColumns();

        LibraryTable.SelectionChanged += LibraryTable_SelectionChanged;
        LibraryTable.RowDoubleClicked += LibraryTable_RowDoubleClicked;
    }

    private void ConfigureLibraryColumns()
    {
        _hdrPartBtn.Content = Pick("型号 ▾", "Part ▾");
        _hdrKindBtn.Content = Pick("类型 ▾", "Type ▾");
        _hdrFreqBtn.Content = Pick("频段 ▾", "Band ▾");
        _hdrAssetBtn.Content = Pick("附件 ▾", "Files ▾");
        LibraryTable.ConfigureColumns(
        [
            new FastTableColumn { HeaderText = Pick("厂商", "Vendor"), Width = new GridLength(82), FontWeight = FontWeights.Bold },
            new FastTableColumn { HeaderElement = _hdrPartBtn, Width = new GridLength(118), FontWeight = FontWeights.Bold },
            new FastTableColumn { HeaderText = Pick("器件名称", "Name"), Width = new GridLength(126) },
            new FastTableColumn { HeaderElement = _hdrKindBtn, Width = new GridLength(88) },
            new FastTableColumn { HeaderElement = _hdrFreqBtn, Width = new GridLength(90) },
            new FastTableColumn { HeaderElement = _hdrGainBtn, Width = new GridLength(82), FontWeight = FontWeights.Bold },
            new FastTableColumn { HeaderElement = _hdrNfBtn, Width = new GridLength(74) },
            new FastTableColumn { HeaderElement = _hdrOip3Btn, Width = new GridLength(96) },
            new FastTableColumn { HeaderText = "OP1dB(dBm)", Width = new GridLength(86) },
            new FastTableColumn { HeaderElement = _hdrAssetBtn, Width = new GridLength(98), FontWeight = FontWeights.Bold, ForegroundResourceKey = "AccentTextBrush" },
            new FastTableColumn { HeaderText = Pick("说明", "Notes"), Width = new GridLength(1, GridUnitType.Star), MinWidth = 70 }
        ]);
    }

    private void InitKindFilterCheckboxes()
    {
        KindPopupChecks.Children.Clear();
        _kindRows.Clear();
        var onlyBtnStyle = (Style)FindResource("PopupOnlyBtn");

        foreach (var (k, aliases) in AllFilterKinds)
        {
            var kind = k;
            string label = kind.DisplayName();

            var row = new DockPanel { Height = 24, LastChildFill = true };
            var onlyBtn = new Button
            {
                Content = Pick("仅选", "Only"),
                Style = onlyBtnStyle,
                Margin = new Thickness(4, 0, 0, 0)
            };
            DockPanel.SetDock(onlyBtn, Dock.Right);
            onlyBtn.Click += (_, _) =>
            {
                SelectSingleKind(kind);
                KindFilterPopup.IsOpen = false;
                ApplyQueryAndRefresh();
            };

            var cb = new CheckBox
            {
                Content = label,
                IsChecked = _selectedKinds.Contains(kind),
                FontSize = 12.0,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 2, 0)
            };
            cb.Checked += (_, _) => OnKindCheckChanged(kind, true);
            cb.Unchecked += (_, _) => OnKindCheckChanged(kind, false);

            row.Children.Add(onlyBtn);
            row.Children.Add(cb);

            _kindRows.Add(new KindRowHandle
            {
                Kind = kind,
                SearchHaystack = $"{label} {aliases}".ToLowerInvariant(),
                Row = row,
                Check = cb
            });
            KindPopupChecks.Children.Add(row);
        }
    }

    private void OnKindCheckChanged(StageKind kind, bool isChecked)
    {
        if (_syncingKindChecks) return;
        if (isChecked) _selectedKinds.Add(kind);
        else _selectedKinds.Remove(kind);
        ApplyQueryAndRefresh();
    }

    private void SelectSingleKind(StageKind target)
    {
        _syncingKindChecks = true;
        try
        {
            _selectedKinds.Clear();
            _selectedKinds.Add(target);
            foreach (var kr in _kindRows)
                kr.Check.IsChecked = kr.Kind == target;
        }
        finally { _syncingKindChecks = false; }
    }

    private void SelectMatchingKindsOnly()
    {
        var visible = _kindRows.Where(kr => kr.Row.Visibility == Visibility.Visible).ToList();
        if (visible.Count == 0) return;
        _syncingKindChecks = true;
        try
        {
            _selectedKinds.Clear();
            var matchSet = visible.Select(v => v.Kind).ToHashSet();
            foreach (var kr in _kindRows)
            {
                bool on = matchSet.Contains(kr.Kind);
                if (on) _selectedKinds.Add(kr.Kind);
                kr.Check.IsChecked = on;
            }
        }
        finally { _syncingKindChecks = false; }
    }

    private void ClearAllKinds()
    {
        _syncingKindChecks = true;
        try
        {
            _selectedKinds.Clear();
            foreach (var kr in _kindRows)
                kr.Check.IsChecked = false;
        }
        finally { _syncingKindChecks = false; }
    }

    private void FilterKindPopupRows()
    {
        string term = (KindSearchBox.Text ?? "").Trim().ToLowerInvariant();
        bool hasTerm = term.Length > 0;

        KindSearchPlaceholder.Visibility = hasTerm ? Visibility.Collapsed : Visibility.Visible;
        KindSearchClearBtn.Visibility = hasTerm ? Visibility.Visible : Visibility.Collapsed;

        int matchCount = 0;
        foreach (var kr in _kindRows)
        {
            bool match = !hasTerm || kr.SearchHaystack.Contains(term, StringComparison.Ordinal);
            kr.Row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match) matchCount++;
        }

        var activePill = (Style)FindResource("ActivePillButton");
        var miniPill = (Style)FindResource("MiniPillButton");
        if (hasTerm)
        {
            KindSelectActionBtn.Content = matchCount > 0 ? Pick($"仅选匹配({matchCount})", $"Match ({matchCount})") : Pick("无匹配", "None");
            KindSelectActionBtn.IsEnabled = matchCount > 0;
            KindSelectActionBtn.Style = matchCount > 0 ? activePill : miniPill;
        }
        else
        {
            KindSelectActionBtn.Content = Loc.Get("Lib.Pop.SelectAll");
            KindSelectActionBtn.IsEnabled = true;
            KindSelectActionBtn.Style = miniPill;
        }
    }

    public void Refresh()
    {
        if (_lastLang != AppLanguage.Current)
        {
            _lastLang = AppLanguage.Current;
            ConfigureLibraryColumns();
            InitKindFilterCheckboxes();
            _lastVendorOrderSig = "";
            _lastChipsSig = "";
            _drawerLoadedEntryId = null;
            _queryDirty = true;
            RefreshAllCalculators();
        }
        var activeStyle = (Style)FindResource("SegmentedBtnActive");
        var normalStyle = (Style)FindResource("SegmentedBtn");
        var libStyle = !_showTools ? activeStyle : normalStyle;
        var toolsStyle = _showTools ? activeStyle : normalStyle;
        if (!ReferenceEquals(TabLibBtn.Style, libStyle)) TabLibBtn.Style = libStyle;
        if (!ReferenceEquals(TabToolsBtn.Style, toolsStyle)) TabToolsBtn.Style = toolsStyle;

        LibraryPanel.Visibility = !_showTools ? Visibility.Visible : Visibility.Collapsed;
        ToolsPanel.Visibility = _showTools ? Visibility.Visible : Visibility.Collapsed;
        LibRightToolbar.Visibility = !_showTools ? Visibility.Visible : Visibility.Collapsed;
        ActiveChipsBar.Visibility = (!_showTools && ActiveChipsPanel.Children.Count > 0)
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateResponsiveLayout();

        if (!_showTools && (_queryDirty || _lastSyncedRev != _app.Library.Revision))
            ExecuteLibraryQuery();
        else if (!_showTools && _drawerOpen)
            UpdateSelectedBarAndDrawer();
    }

    private void ApplyQueryAndRefresh()
    {
        _queryDirty = true;
        if (_ready && !_showTools)
            ExecuteLibraryQuery();
    }

    private void ExecuteLibraryQuery()
    {
        _queryDirty = false;
        _lastSyncedRev = _app.Library.Revision;

        _query.SearchText = (LibSearchBox.Text ?? "").Trim();
        _query.Kinds = _selectedKinds.Count == AllFilterKinds.Length ? null : new HashSet<StageKind>(_selectedKinds);

        LibraryQueryResult res;
        if (_selectedKinds.Count == 0)
        {
            res = new LibraryQueryResult
            {
                Items = new(),
                TotalMatchingAllVendors = 0,
                TotalMatchingSelectedVendor = 0,
                TotalLibraryCount = _app.Library.Query(new LibraryQuery { Limit = 50 }).TotalLibraryCount,
                VendorCounts = new()
            };
        }
        else
        {
            res = _app.Library.Query(_query);
            if (!string.IsNullOrWhiteSpace(_query.Vendor)
                && !res.VendorCounts.Any(v => string.Equals(v.Vendor, _query.Vendor, StringComparison.OrdinalIgnoreCase)))
            {
                _query.Vendor = null;
                res = _app.Library.Query(_query);
            }
        }

        _lastResult = res;

        SyncVendorSidebar(res);
        SyncHeaderFilterStyles();
        SyncActiveChips();

        _rows = res.Items.Select(LibRowVm.From).ToList();

        int targetIdx = -1;
        if (_rows.Count > 0)
        {
            int idx = _selectedEntryId != null
                ? _rows.FindIndex(r => r.EntryId == _selectedEntryId)
                : 0;
            targetIdx = idx >= 0 ? idx : 0;
            _selectedEntryId = _rows[targetIdx].EntryId;
        }
        else
        {
            _selectedEntryId = null;
        }

        LibraryTable.SetItems(_rows, selectedIndex: targetIdx, resetScroll: true);
        UpdateSelectedBarAndDrawer();
    }

    private void SyncVendorSidebar(LibraryQueryResult res)
    {
        VendorTotalBadge.Text = res.TotalMatchingAllVendors.ToString();

        string orderSig = string.Join("|", res.VendorCounts.Select(v => v.Vendor));
        if (_lastVendorOrderSig == orderSig && _vendorButtons.Count == res.VendorCounts.Count + 1)
        {
            _vendorButtons[0].CountText.Text = res.TotalMatchingAllVendors.ToString();
            for (int i = 0; i < res.VendorCounts.Count; i++)
                _vendorButtons[i + 1].CountText.Text = res.VendorCounts[i].Count.ToString();
            UpdateVendorButtonStyles();
            return;
        }

        _lastVendorOrderSig = orderSig;
        LibVendorPanel.Children.Clear();
        _vendorButtons.Clear();

        var navActive = (Style)FindResource("NavButtonActive");
        var navNormal = (Style)FindResource("NavButton");

        void AddVendorBtn(string label, int count, string? vendorKey)
        {
            bool active = vendorKey == null
                ? _query.Vendor == null
                : string.Equals(_query.Vendor, vendorKey, StringComparison.OrdinalIgnoreCase);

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
            dp.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });

            var btn = new Button
            {
                Content = dp,
                Style = active ? navActive : navNormal,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 6, 9, 6),
                FontSize = 12.0,
                Margin = new Thickness(0, 0, 0, 3)
            };
            btn.Click += (_, _) =>
            {
                bool same = vendorKey == null
                    ? _query.Vendor == null
                    : string.Equals(_query.Vendor, vendorKey, StringComparison.OrdinalIgnoreCase);
                if (same) return;
                _query.Vendor = vendorKey;
                UpdateVendorButtonStyles();
                ApplyQueryAndRefresh();
            };

            _vendorButtons.Add(new VendorButtonHandle { VendorKey = vendorKey, Button = btn, CountText = cntTb });
            LibVendorPanel.Children.Add(btn);
        }

        AddVendorBtn(Pick("全部厂商", "All Vendors"), res.TotalMatchingAllVendors, null);
        foreach (var vc in res.VendorCounts)
            AddVendorBtn(vc.Vendor, vc.Count, vc.Vendor);
    }

    private void UpdateVendorButtonStyles()
    {
        var navActive = (Style)FindResource("NavButtonActive");
        var navNormal = (Style)FindResource("NavButton");

        foreach (var vh in _vendorButtons)
        {
            bool active = vh.VendorKey == null
                ? _query.Vendor == null
                : string.Equals(_query.Vendor, vh.VendorKey, StringComparison.OrdinalIgnoreCase);
            var targetStyle = active ? navActive : navNormal;
            if (!ReferenceEquals(vh.Button.Style, targetStyle)) vh.Button.Style = targetStyle;
            vh.CountText.SetResourceReference(TextBlock.ForegroundProperty, active ? "AccentTextBrush" : "TextMutedBrush");
        }
    }

    private void SyncHeaderFilterStyles()
    {
        var normal = (Style)FindResource("HeaderFilterButton");
        var active = (Style)FindResource("HeaderFilterButtonActive");

        _hdrPartBtn.Style = _query.SortField == LibrarySortField.PartNumber ? active : normal;
        _hdrKindBtn.Style = _selectedKinds.Count < AllFilterKinds.Length ? active : normal;
        _hdrFreqBtn.Style = _query.FreqFilter != LibraryFreqFilter.All ? active : normal;
        _hdrGainBtn.Style = (_query.MinGainDb.HasValue || _query.MaxGainDb.HasValue || _query.SortField == LibrarySortField.Gain) ? active : normal;
        _hdrNfBtn.Style = (_query.MaxNfDb.HasValue || _query.SortField == LibrarySortField.Nf) ? active : normal;
        _hdrOip3Btn.Style = (_query.MinOip3Dbm.HasValue || _query.SortField == LibrarySortField.Oip3) ? active : normal;
        _hdrAssetBtn.Style = (_query.AssetFilter != LibraryAssetFilter.All || _query.OnlyWithS2pScope) ? active : normal;
    }

    private void SyncActiveChips()
    {
        var specs = new List<(string Text, Action OnClear)>(8);

        if (_selectedKinds.Count < AllFilterKinds.Length)
        {
            string label = _selectedKinds.Count == 0
                ? Pick("类型: 无", "Type: None")
                : Pick(
                    $"类型: {string.Join("/", _selectedKinds.Take(2).Select(k => k.DisplayName()))}{(_selectedKinds.Count > 2 ? $" 等{_selectedKinds.Count}类" : "")}",
                    $"Type: {string.Join("/", _selectedKinds.Take(2).Select(k => k.DisplayName()))}{(_selectedKinds.Count > 2 ? $" +{_selectedKinds.Count - 2}" : "")}");
            specs.Add((label, SelectAllKinds));
        }
        if (_query.FreqFilter != LibraryFreqFilter.All)
        {
            string fl = _query.FreqFilter switch
            {
                LibraryFreqFilter.LowAndIf => Pick("频段 ≤ 3.5 GHz", "Band ≤ 3.5 GHz"),
                LibraryFreqFilter.Broadband2To18 => Pick("频段 2–18 GHz", "Band 2–18 GHz"),
                _ => Pick("频段 ≥ 6 GHz", "Band ≥ 6 GHz")
            };
            specs.Add((fl, () => _query.FreqFilter = LibraryFreqFilter.All));
        }
        if (_query.MinGainDb.HasValue) specs.Add(($"Gain ≥ {_query.MinGainDb.Value:0.#} dB", () => _query.MinGainDb = null));
        if (_query.MaxGainDb.HasValue) specs.Add(($"Gain ≤ {_query.MaxGainDb.Value:0.#} dB", () => _query.MaxGainDb = null));
        if (_query.MaxNfDb.HasValue) specs.Add(($"NF ≤ {_query.MaxNfDb.Value:0.#} dB", () => _query.MaxNfDb = null));
        if (_query.MinOip3Dbm.HasValue) specs.Add(($"OIP3 ≥ {_query.MinOip3Dbm.Value:0.#} dBm", () => _query.MinOip3Dbm = null));
        if (_query.AssetFilter != LibraryAssetFilter.All)
        {
            var capturedFilter = _query.AssetFilter;
            string al = capturedFilter switch
            {
                LibraryAssetFilter.HasS2p => Pick("含 S2P", "Has S2P"),
                LibraryAssetFilter.HasPdf => Pick("含 PDF", "Has PDF"),
                _ => Pick("含阻抗匹配", "Has Match")
            };
            specs.Add((al, () =>
            {
                _query.AssetFilter = LibraryAssetFilter.All;
                if (capturedFilter == LibraryAssetFilter.HasS2p)
                    _query.OnlyWithS2pScope = false;
            }));
        }
        if (_query.OnlyWithS2pScope && _query.AssetFilter != LibraryAssetFilter.HasS2p)
        {
            specs.Add((Pick("含 S2P", "Has S2P"), () => _query.OnlyWithS2pScope = false));
        }
        if (_query.SortField != LibrarySortField.Default)
        {
            string sl = _query.SortField switch
            {
                LibrarySortField.PartNumber => _query.SortDescending ? Pick("型号 Z→A", "Part Z→A") : Pick("型号 A→Z", "Part A→Z"),
                LibrarySortField.Gain => _query.SortDescending ? Pick("Gain 降序", "Gain ↓") : Pick("Gain 升序", "Gain ↑"),
                LibrarySortField.Nf => _query.SortDescending ? Pick("NF 降序", "NF ↓") : Pick("NF 升序", "NF ↑"),
                _ => _query.SortDescending ? Pick("OIP3 降序", "OIP3 ↓") : Pick("OIP3 升序", "OIP3 ↑")
            };
            specs.Add((sl, () => { _query.SortField = LibrarySortField.Default; _query.SortDescending = false; }));
        }

        string sig = string.Join("|", specs.Select(s => s.Text));
        if (sig != _lastChipsSig)
        {
            _lastChipsSig = sig;
            ActiveChipsPanel.Children.Clear();
            var chipStyle = (Style)FindResource("ActivePillButton");
            foreach (var (text, onClear) in specs)
            {
                var clearAction = onClear;
                var btn = new Button
                {
                    Content = $"{text} ×",
                    Style = chipStyle,
                    Height = 22,
                    Padding = new Thickness(8, 0, 8, 0),
                    FontSize = 12.0,
                    Margin = new Thickness(0, 0, 5, 0)
                };
                btn.Click += (_, _) => { clearAction(); ApplyQueryAndRefresh(); };
                ActiveChipsPanel.Children.Add(btn);
            }
        }

        ActiveChipsBar.Visibility = (!_showTools && specs.Count > 0)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ActiveChipsScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ActiveChipsScroll.ScrollableWidth <= 0) return;
        ActiveChipsScroll.ScrollToHorizontalOffset(ActiveChipsScroll.HorizontalOffset - e.Delta * 0.4);
        e.Handled = true;
    }

    private void SelectAllKinds()
    {
        _syncingKindChecks = true;
        try
        {
            _selectedKinds.Clear();
            foreach (var kr in _kindRows)
            {
                _selectedKinds.Add(kr.Kind);
                kr.Check.IsChecked = true;
            }
        }
        finally { _syncingKindChecks = false; }
    }

    private LibraryEntry? GetSelectedEntry() =>
        LibraryTable.SelectedItem is LibRowVm row ? row.Entry : null;

    private void LibraryTable_SelectionChanged(object? sender, EventArgs e)
    {
        _selectedEntryId = GetSelectedEntry()?.Id;
        UpdateSelectedBarAndDrawer();
    }

    private void LibraryTable_RowDoubleClicked(object? sender, IFastTableRow row)
    {
        if (row is LibRowVm)
            EditSelected_Click(this, new RoutedEventArgs());
    }

    // =========================================================================
    // Header Popup Openers & Filter/Sort Click Handlers
    // =========================================================================
    private void OpenPopup(Popup popup, FrameworkElement anchor)
    {
        if (UiHelpers.ConsumePopupToggleClose(popup, anchor)) return;
        popup.PlacementTarget = anchor;
        popup.IsOpen = true;
    }

    private void HdrPartBtn_Click(object s, RoutedEventArgs e) => OpenPopup(PartSortPopup, _hdrPartBtn);
    private void HdrKindBtn_Click(object s, RoutedEventArgs e) => OpenPopup(KindFilterPopup, _hdrKindBtn);
    private void HdrFreqBtn_Click(object s, RoutedEventArgs e) => OpenPopup(FreqFilterPopup, _hdrFreqBtn);
    private void HdrGainBtn_Click(object s, RoutedEventArgs e) => OpenPopup(GainFilterPopup, _hdrGainBtn);
    private void HdrNfBtn_Click(object s, RoutedEventArgs e) => OpenPopup(NfFilterPopup, _hdrNfBtn);
    private void HdrOip3Btn_Click(object s, RoutedEventArgs e) => OpenPopup(Oip3FilterPopup, _hdrOip3Btn);
    private void HdrAssetBtn_Click(object s, RoutedEventArgs e) => OpenPopup(AssetFilterPopup, _hdrAssetBtn);

    private void KindFilterPopup_Opened(object? sender, EventArgs e)
    {
        KindSearchBox.Text = "";
        FilterKindPopupRows();
        Dispatcher.BeginInvoke(() =>
        {
            KindSearchBox.Focus();
            Keyboard.Focus(KindSearchBox);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void KindSearchBox_TextChanged(object sender, TextChangedEventArgs e) => FilterKindPopupRows();

    private void KindSearchClear_Click(object sender, RoutedEventArgs e)
    {
        KindSearchBox.Text = "";
        KindSearchBox.Focus();
    }

    private void KindSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (!string.IsNullOrWhiteSpace(KindSearchBox.Text))
            {
                SelectMatchingKindsOnly();
                ApplyQueryAndRefresh();
            }
            KindFilterPopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            KindFilterPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void KindSelectAction_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(KindSearchBox.Text))
        {
            SelectMatchingKindsOnly();
            ApplyQueryAndRefresh();
            KindFilterPopup.IsOpen = false;
        }
        else
        {
            SelectAllKinds();
            ApplyQueryAndRefresh();
        }
    }

    private void KindClearAll_Click(object sender, RoutedEventArgs e)
    {
        ClearAllKinds();
        ApplyQueryAndRefresh();
    }

    private void KindApplyClose_Click(object s, RoutedEventArgs e) => KindFilterPopup.IsOpen = false;

    private void SortPartAsc_Click(object s, RoutedEventArgs e) { PartSortPopup.IsOpen = false; _query.SortField = LibrarySortField.PartNumber; _query.SortDescending = false; ApplyQueryAndRefresh(); }
    private void SortPartDesc_Click(object s, RoutedEventArgs e) { PartSortPopup.IsOpen = false; _query.SortField = LibrarySortField.PartNumber; _query.SortDescending = true; ApplyQueryAndRefresh(); }
    private void SortDefault_Click(object s, RoutedEventArgs e) { PartSortPopup.IsOpen = false; _query.SortField = LibrarySortField.Default; _query.SortDescending = false; ApplyQueryAndRefresh(); }

    private void FreqAll_Click(object s, RoutedEventArgs e) { FreqFilterPopup.IsOpen = false; _query.FreqFilter = LibraryFreqFilter.All; ApplyQueryAndRefresh(); }
    private void FreqLowIf_Click(object s, RoutedEventArgs e) { FreqFilterPopup.IsOpen = false; _query.FreqFilter = LibraryFreqFilter.LowAndIf; ApplyQueryAndRefresh(); }
    private void FreqWide_Click(object s, RoutedEventArgs e) { FreqFilterPopup.IsOpen = false; _query.FreqFilter = LibraryFreqFilter.Broadband2To18; ApplyQueryAndRefresh(); }
    private void FreqHigh_Click(object s, RoutedEventArgs e) { FreqFilterPopup.IsOpen = false; _query.FreqFilter = LibraryFreqFilter.MicrowaveHigh; ApplyQueryAndRefresh(); }

    private void SortGainDesc_Click(object s, RoutedEventArgs e) { GainFilterPopup.IsOpen = false; _query.SortField = LibrarySortField.Gain; _query.SortDescending = true; ApplyQueryAndRefresh(); }
    private void SortGainAsc_Click(object s, RoutedEventArgs e) { GainFilterPopup.IsOpen = false; _query.SortField = LibrarySortField.Gain; _query.SortDescending = false; ApplyQueryAndRefresh(); }
    private void GainGe15_Click(object s, RoutedEventArgs e) { GainFilterPopup.IsOpen = false; _query.MinGainDb = 15.0; _query.MaxGainDb = null; ApplyQueryAndRefresh(); }
    private void GainActive_Click(object s, RoutedEventArgs e) { GainFilterPopup.IsOpen = false; _query.MinGainDb = 0.01; _query.MaxGainDb = null; ApplyQueryAndRefresh(); }
    private void GainPassive_Click(object s, RoutedEventArgs e) { GainFilterPopup.IsOpen = false; _query.MinGainDb = null; _query.MaxGainDb = 0.0; ApplyQueryAndRefresh(); }
    private void GainAll_Click(object s, RoutedEventArgs e) { GainFilterPopup.IsOpen = false; _query.MinGainDb = null; _query.MaxGainDb = null; ApplyQueryAndRefresh(); }

    private void SortNfAsc_Click(object s, RoutedEventArgs e) { NfFilterPopup.IsOpen = false; _query.SortField = LibrarySortField.Nf; _query.SortDescending = false; ApplyQueryAndRefresh(); }
    private void SortNfDesc_Click(object s, RoutedEventArgs e) { NfFilterPopup.IsOpen = false; _query.SortField = LibrarySortField.Nf; _query.SortDescending = true; ApplyQueryAndRefresh(); }
    private void NfLe25_Click(object s, RoutedEventArgs e) { NfFilterPopup.IsOpen = false; _query.MaxNfDb = 2.5; ApplyQueryAndRefresh(); }
    private void NfLe50_Click(object s, RoutedEventArgs e) { NfFilterPopup.IsOpen = false; _query.MaxNfDb = 5.0; ApplyQueryAndRefresh(); }
    private void NfAll_Click(object s, RoutedEventArgs e) { NfFilterPopup.IsOpen = false; _query.MaxNfDb = null; ApplyQueryAndRefresh(); }

    private void SortOip3Desc_Click(object s, RoutedEventArgs e) { Oip3FilterPopup.IsOpen = false; _query.SortField = LibrarySortField.Oip3; _query.SortDescending = true; ApplyQueryAndRefresh(); }
    private void SortOip3Asc_Click(object s, RoutedEventArgs e) { Oip3FilterPopup.IsOpen = false; _query.SortField = LibrarySortField.Oip3; _query.SortDescending = false; ApplyQueryAndRefresh(); }
    private void Oip3Ge30_Click(object s, RoutedEventArgs e) { Oip3FilterPopup.IsOpen = false; _query.MinOip3Dbm = 30.0; ApplyQueryAndRefresh(); }
    private void Oip3All_Click(object s, RoutedEventArgs e) { Oip3FilterPopup.IsOpen = false; _query.MinOip3Dbm = null; ApplyQueryAndRefresh(); }

    private void AssetAll_Click(object s, RoutedEventArgs e) { AssetFilterPopup.IsOpen = false; _query.AssetFilter = LibraryAssetFilter.All; _query.OnlyWithS2pScope = false; ApplyQueryAndRefresh(); }
    private void AssetS2p_Click(object s, RoutedEventArgs e) { AssetFilterPopup.IsOpen = false; _query.AssetFilter = LibraryAssetFilter.HasS2p; _query.OnlyWithS2pScope = true; ApplyQueryAndRefresh(); }
    private void AssetPdf_Click(object s, RoutedEventArgs e) { AssetFilterPopup.IsOpen = false; _query.AssetFilter = LibraryAssetFilter.HasPdf; _query.OnlyWithS2pScope = false; ApplyQueryAndRefresh(); }
    private void AssetMatch_Click(object s, RoutedEventArgs e) { AssetFilterPopup.IsOpen = false; _query.AssetFilter = LibraryAssetFilter.HasMatching; _query.OnlyWithS2pScope = false; ApplyQueryAndRefresh(); }

    private void ClearAllFilters_Click(object s, RoutedEventArgs e)
    {
        SelectAllKinds();
        _query.Vendor = null;
        _query.OnlyWithS2pScope = false;
        _query.FreqFilter = LibraryFreqFilter.All;
        _query.MinGainDb = null;
        _query.MaxGainDb = null;
        _query.MaxNfDb = null;
        _query.MinOip3Dbm = null;
        _query.AssetFilter = LibraryAssetFilter.All;
        _query.SortField = LibrarySortField.Default;
        _query.SortDescending = false;
        if (!string.IsNullOrEmpty(LibSearchBox.Text))
        {
            _suppressSearchEvent = true;
            try { LibSearchBox.Text = ""; }
            finally { _suppressSearchEvent = false; }
        }
        UpdateSearchPlaceholder();
        UpdateVendorButtonStyles();
        ApplyQueryAndRefresh();
    }

    // =========================================================================
    // Tab Switching & Library Management Actions (Pure Catalog Management)
    // =========================================================================
    private void TabLib_Click(object s, RoutedEventArgs e) { if (_showTools) { _showTools = false; Refresh(); } }
    private void TabTools_Click(object s, RoutedEventArgs e) { if (!_showTools) { _showTools = true; Refresh(); } }
    private void LibSearch_Changed(object s, TextChangedEventArgs e)
    {
        UpdateSearchPlaceholder();
        if (_suppressSearchEvent) return;
        ApplyQueryAndRefresh();
    }

    private void NewEntry_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new LibraryEntryEditorDialog(null) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true && dlg.ResultEntry != null)
        {
            _app.Library.UpsertEntry(dlg.ResultEntry);
            _selectedEntryId = dlg.ResultEntry.Id;
            _app.StatusMessage = Pick($"已新增器件：{dlg.ResultEntry.Stage.PartNumber}", $"Added component: {dlg.ResultEntry.Stage.PartNumber}");
            _app.Notify();
        }
    }

    private void EditSelected_Click(object sender, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        var fresh = _app.Library.GetById(entry.Id) ?? entry;
        var dlg = new LibraryEntryEditorDialog(fresh) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true && dlg.ResultEntry != null)
        {
            _app.Library.UpsertEntry(dlg.ResultEntry, replaceAssets: dlg.ReplaceAssetsOnSave);
            _selectedEntryId = dlg.ResultEntry.Id;
            _app.StatusMessage = Pick($"已更新器件：{dlg.ResultEntry.Stage.PartNumber}", $"Updated component: {dlg.ResultEntry.Stage.PartNumber}");
            _app.Notify();
        }
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var entry = GetSelectedEntry();
        if (entry == null) return;
        var confirm = ModernMessageDialog.Show(
            Window.GetWindow(this),
            Pick($"确定从本地器件库移除 {entry.Vendor} {entry.Stage.PartNumber}（{entry.Stage.Name}）？\n移除后不可撤销。", $"Remove {entry.Vendor} {entry.Stage.PartNumber} ({entry.Stage.Name}) from the local library?\nThis cannot be undone."),
            Pick("删除器件", "Delete Component"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            primaryText: Pick("确认删除", "Delete"),
            secondaryText: Loc.Get("Common.Cancel"),
            destructivePrimary: true);
        if (confirm != MessageBoxResult.Yes) return;

        _app.Library.RemoveById(entry.Id);
        _selectedEntryId = null;
        _app.StatusMessage = Pick($"已移除：{entry.Stage.PartNumber}", $"Removed: {entry.Stage.PartNumber}");
        _app.Notify();
    }

    private void ImportLib_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = Pick("导入器件库 (.rflib / JSON / CSV)", "Import Component Library (.rflib / JSON / CSV)"),
            Filter = Pick("支持的器件库 (*.rflib;*.json;*.csv)|*.rflib;*.json;*.csv|RFPlanner 器件包 (*.rflib)|*.rflib|JSON 文件 (*.json)|*.json|CSV 表格 (*.csv)|*.csv", "Supported Libraries (*.rflib;*.json;*.csv)|*.rflib;*.json;*.csv|RFPlanner Pack (*.rflib)|*.rflib|JSON (*.json)|*.json|CSV (*.csv)|*.csv"),
            InitialDirectory = WorkspacePaths.LibraryDir()
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            try
            {
                var (added, updated) = _app.Library.ImportFromFile(dlg.FileName);
                _app.StatusMessage = Pick($"已导入器件库：新增 {added} 款，更新 {updated} 款", $"Imported library: {added} added, {updated} updated.");
                _app.Notify();
                ModernMessageDialog.Show(Window.GetWindow(this), Pick($"导入完成：新增 {added} 款，更新 {updated} 款。", $"Import complete: {added} added, {updated} updated."), Pick("导入器件库", "Import Library"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                ModernMessageDialog.Show(Window.GetWindow(this), Pick($"导入失败：{ex.Message}", $"Import failed: {ex.Message}"), Pick("导入器件库", "Import Library"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void ExportMenuBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ExportMenuBtn.ContextMenu != null)
        {
            ExportMenuBtn.ContextMenu.PlacementTarget = ExportMenuBtn;
            ExportMenuBtn.ContextMenu.Placement = PlacementMode.Bottom;
            ExportMenuBtn.ContextMenu.IsOpen = true;
        }
    }

    private void ExportLibRflib_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = Pick("导出 .rflib 器件包（含参数与 S2P/PDF/匹配附件）", "Export .rflib Component Pack (with S2P/PDF/Matching)"),
            Filter = Pick("RFPlanner 器件包 (*.rflib)|*.rflib", "RFPlanner Pack (*.rflib)|*.rflib"),
            FileName = "rfplanner_library_pack.rflib",
            InitialDirectory = WorkspacePaths.LibraryPackagesDir()
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            try
            {
                _app.Library.ExportRflib(dlg.FileName);
                _app.StatusMessage = Pick($"已导出器件包：{System.IO.Path.GetFileName(dlg.FileName)}", $"Exported pack: {System.IO.Path.GetFileName(dlg.FileName)}");
                _app.Notify();
            }
            catch (Exception ex)
            {
                ModernMessageDialog.Show(Window.GetWindow(this), Pick($"导出失败：{ex.Message}", $"Export failed: {ex.Message}"), Pick("导出器件包", "Export Pack"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void ExportLibCsv_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = Pick("导出器件库 CSV 表格", "Export Library CSV Table"),
            Filter = Pick("CSV 文件 (*.csv)|*.csv", "CSV Files (*.csv)|*.csv"),
            FileName = "rfplanner_components.csv",
            InitialDirectory = WorkspacePaths.ExportsDir()
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            try
            {
                _app.Library.ExportCsv(dlg.FileName);
                _app.StatusMessage = Pick($"已导出 CSV：{System.IO.Path.GetFileName(dlg.FileName)}", $"Exported CSV: {System.IO.Path.GetFileName(dlg.FileName)}");
                _app.Notify();
            }
            catch (Exception ex)
            {
                ModernMessageDialog.Show(Window.GetWindow(this), Pick($"导出失败：{ex.Message}", $"Export failed: {ex.Message}"), Pick("导出 CSV", "Export CSV"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void ExportLibCsvTemplate_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = Pick("下载器件库批量导入 CSV 模板", "Download CSV Import Template"),
            Filter = Pick("CSV 模板文件 (*.csv)|*.csv", "CSV Template (*.csv)|*.csv"),
            FileName = "rfplanner_import_template.csv",
            InitialDirectory = WorkspacePaths.LibraryDir()
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            try
            {
                ComponentLibrary.ExportCsvTemplate(dlg.FileName);
                _app.StatusMessage = Pick($"已生成 CSV 批量导入模板：{System.IO.Path.GetFileName(dlg.FileName)}", $"Saved CSV import template: {System.IO.Path.GetFileName(dlg.FileName)}");
                _app.Notify();
            }
            catch (Exception ex)
            {
                ModernMessageDialog.Show(Window.GetWindow(this), Pick($"生成模板失败：{ex.Message}", $"Failed to save template: {ex.Message}"), Pick("下载 CSV 模板", "CSV Template"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
