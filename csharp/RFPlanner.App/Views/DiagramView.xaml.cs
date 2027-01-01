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
using RFPlanner.App.State;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Localization;
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class DiagramView : UserControl
{
    private readonly AppController _app;
    private double _zoom = 1.0;
    private double _customZoom = 1.0;
    private bool _panning;
    private Point _panStart;
    private double _panStartH;
    private double _panStartV;

    private bool _customPanning;
    private Point _customPanStart;
    private double _customPanH;
    private double _customPanV;

    private bool _syncingInspector;
    private Point _paletteDragStart;
    private DiagramSymbolKind? _paletteDragSymbol;
    private readonly List<CustomDiagramDocument> _customUndo = new();
    private readonly List<CustomDiagramDocument> _customRedo = new();
    private readonly List<long> _customUndoSeqs = new();
    private readonly List<long> _customRedoSeqs = new();
    private static readonly string[] GroupColorKeys =
        ["slate", "blue", "green", "violet", "amber", "red", "teal", "indigo", "rose", "emerald"];

    private CustomDiagramDocument? _boundDocRef;
    private string? _textUndoCoalesceKey;
    private bool _paletteExpanded;
    private bool _inspectorOpen = true;
    private bool _userInspectorOverride;
    private UiLanguage _lastLang = AppLanguage.Current;

    public DiagramView(AppController app, bool initialRefresh = true)
    {
        InitializeComponent();
        _app = app;
        InitCustomPalette();
        InitNodeSymbolCombo();

        CustomCanvas.SelectionChanged += SyncInspector;
        CustomCanvas.BeforeMutate += PushCustomUndo;
        CustomCanvas.BeforeCoalescedMutate += PushCoalescedTextUndo;
        CustomCanvas.CancelMutate += PopLastCustomUndo;
        CustomCanvas.DocumentMutated += OnCustomDocumentMutated;
        CustomCanvas.NodeDoubleClicked += _ =>
        {
            if (!_inspectorOpen) SetInspectorOpen(true, userInitiated: true);
            SyncInspector();
            NodeTitleBox.Focus();
            NodeTitleBox.SelectAll();
        };
        CustomCanvas.GroupDoubleClicked += _ =>
        {
            if (!_inspectorOpen) SetInspectorOpen(true, userInitiated: true);
            SyncInspector();
            GroupTitleBox.Focus();
            GroupTitleBox.SelectAll();
        };
        CustomCanvas.AutoArrangeRequested += RunAutoArrange;
        CustomCanvas.UndoRequested += DoCustomUndo;
        CustomCanvas.RedoRequested += DoCustomRedo;
        DiagramScroller.LostMouseCapture += (_, _) =>
        {
            if (!_panning) return;
            _panning = false;
            DiagramScroller.Cursor = Cursors.Hand;
        };
        CustomScroller.LostMouseCapture += (_, _) =>
        {
            if (!_customPanning) return;
            _customPanning = false;
            CustomScroller.Cursor = Cursors.Arrow;
        };
        NodeWidthBox.LostKeyboardFocus += NodeSize_LostFocus;
        NodeHeightBox.LostKeyboardFocus += NodeSize_LostFocus;
        GroupWidthBox.LostKeyboardFocus += GroupSize_LostFocus;
        GroupHeightBox.LostKeyboardFocus += GroupSize_LostFocus;
        GroupTitleBox.LostKeyboardFocus += (_, _) => ResetGroupRenameSession();
        _app.RegisterWeakProjectSavedHandler(this, static v => v.ResetCustomTextUndoCoalesce());
        Loaded += (_, _) => _app.RegisterWeakProjectSavedHandler(this, static v => v.ResetCustomTextUndoCoalesce());
        Unloaded += (_, _) => _app.UnregisterWeakProjectSavedHandler(this);
        SizeChanged += (_, _) => ApplyResponsiveCustomPanes();

        if (initialRefresh) Refresh();
    }

    internal void ResetCustomTextUndoCoalesce()
    {
        _textUndoCoalesceKey = null;
        ResetGroupRenameSession();
    }

    private void InitNodeSymbolCombo()
    {
        NodeSymbolCombo.Items.Clear();
        foreach (var meta in DiagramSymbolCatalog.All)
            NodeSymbolCombo.Items.Add(meta.PaletteLabel);
    }

    private void InitCustomPalette()
    {
        SymbolPaletteHost.Children.Clear();
        PaletteCol.Width = new GridLength(_paletteExpanded ? 192 : 72);
        PaletteHeaderText.Visibility = _paletteExpanded ? Visibility.Visible : Visibility.Collapsed;
        PaletteExpandIcon.Icon = _paletteExpanded ? LucideIconKind.ArrowLeft : LucideIconKind.ArrowRight;

        bool firstGroup = true;
        foreach (var grp in DiagramSymbolCatalog.All.GroupBy(m => m.Category))
        {
            if (_paletteExpanded)
            {
                var hdr = new TextBlock
                {
                    Text = grp.Key,
                    FontSize = 12.0,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(2, 6, 2, 4)
                };
                hdr.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                SymbolPaletteHost.Children.Add(hdr);
            }
            else if (!firstGroup)
            {
                var sep = new Border { Height = 1, Margin = new Thickness(4, 5, 4, 5) };
                sep.SetResourceReference(Border.BackgroundProperty, "HairlineBrush");
                SymbolPaletteHost.Children.Add(sep);
            }
            firstGroup = false;

            var grid = new UniformGrid { Columns = _paletteExpanded ? 2 : 1, Margin = new Thickness(0, 0, 0, 3) };
            foreach (var meta in grp)
            {
                var localMeta = meta;
                var tile = new Border
                {
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = _paletteExpanded ? new Thickness(4, 5, 4, 4) : new Thickness(2, 4, 2, 4),
                    Margin = new Thickness(2),
                    Cursor = Cursors.Hand,
                    ToolTip = Pick($"{localMeta.PaletteLabel}（{localMeta.Category}）· 点击添加或拖拽至画布", $"{localMeta.PaletteLabel} ({localMeta.Category}) · Click to add or drag to canvas")
                };
                tile.SetResourceReference(Border.BackgroundProperty, "GlassCardBrush");
                tile.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                sp.Children.Add(new CustomSymbolThumb { Symbol = localMeta.Kind, HorizontalAlignment = HorizontalAlignment.Center });
                if (_paletteExpanded)
                {
                    var lbl = new TextBlock
                    {
                        Text = localMeta.PaletteLabel,
                        FontSize = 10,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 2, 0, 0)
                    };
                    lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                    sp.Children.Add(lbl);
                }
                tile.Child = sp;

                tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "HoverSurfaceBrush");
                tile.MouseLeave += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "GlassCardBrush");
                tile.MouseLeftButtonDown += (_, e) =>
                {
                    _paletteDragStart = e.GetPosition(this);
                    _paletteDragSymbol = localMeta.Kind;
                };
                tile.MouseMove += (_, e) =>
                {
                    if (_paletteDragSymbol == localMeta.Kind && e.LeftButton == MouseButtonState.Pressed)
                    {
                        var cur = e.GetPosition(this);
                        if (Math.Abs(cur.X - _paletteDragStart.X) > 6 || Math.Abs(cur.Y - _paletteDragStart.Y) > 6)
                        {
                            _paletteDragSymbol = null;
                            var data = new DataObject(CustomDiagramCanvas.DragSymbolFormat, localMeta.Kind);
                            DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy);
                        }
                    }
                };
                tile.MouseLeave += (_, _) => { if (_paletteDragSymbol == localMeta.Kind && Mouse.LeftButton != MouseButtonState.Pressed) _paletteDragSymbol = null; };
                tile.MouseLeftButtonUp += (_, _) =>
                {
                    if (_paletteDragSymbol == localMeta.Kind)
                    {
                        _paletteDragSymbol = null;
                        CustomCanvas.AddSymbolNode(localMeta.Kind);
                        CustomCanvas.Focus();
                    }
                };

                grid.Children.Add(tile);
            }
            SymbolPaletteHost.Children.Add(grid);
        }
    }

    public bool HasActiveCustomDiagramTransientOp =>
        _app.DiagramMode == DiagramViewMode.CustomEditor && CustomCanvas.HasActiveTransientOp;

    private void TogglePaletteExpand_Click(object s, RoutedEventArgs e)
    {
        _paletteExpanded = !_paletteExpanded;
        InitCustomPalette();
        if (_paletteExpanded && _inspectorOpen && ActualWidth > 200.0 && ActualWidth < 960.0)
            SetInspectorOpen(false, userInitiated: false);
    }

    private void ToggleInspector_Click(object s, RoutedEventArgs e) => SetInspectorOpen(!_inspectorOpen, userInitiated: true);

    private void SetInspectorOpen(bool open, bool userInitiated)
    {
        if (userInitiated) _userInspectorOverride = true;
        _inspectorOpen = open;
        InspectorCol.Width = open ? new GridLength(220) : new GridLength(0);
        InspectorGapCol.Width = open ? new GridLength(10) : new GridLength(0);
        CustomInspectorCard.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        InspectorToggleBtn.Style = (Style)FindResource(open ? "CompactActivePillButton" : "CompactPillButton");
    }

    private void ApplyResponsiveCustomPanes()
    {
        if (_app.DiagramMode != DiagramViewMode.CustomEditor || _userInspectorOverride) return;
        bool shouldOpen = ActualWidth >= 960.0;
        if (shouldOpen != _inspectorOpen)
            SetInspectorOpen(shouldOpen, userInitiated: false);
    }

    private void CanvasMenu_Click(object s, RoutedEventArgs e)
    {
        if (BtnCanvasMenu.ContextMenu != null)
        {
            BtnCanvasMenu.ContextMenu.PlacementTarget = BtnCanvasMenu;
            BtnCanvasMenu.ContextMenu.Placement = PlacementMode.Bottom;
            BtnCanvasMenu.ContextMenu.IsOpen = true;
        }
    }

    public void Refresh()
    {
        if (_lastLang != AppLanguage.Current)
        {
            _lastLang = AppLanguage.Current;
            InitCustomPalette();
            _syncingInspector = true;
            InitNodeSymbolCombo();
            _syncingInspector = false;
        }

        var active = (Style)FindResource("SegmentedBtnActive");
        var mini = (Style)FindResource("SegmentedBtn");

        var mode = _app.DiagramMode;
        BtnBrief.Style = mode == DiagramViewMode.Brief ? active : mini;
        BtnDetailed.Style = mode == DiagramViewMode.Detailed ? active : mini;
        BtnCustom.Style = mode == DiagramViewMode.CustomEditor ? active : mini;

        bool isCustom = mode == DiagramViewMode.CustomEditor;
        ReadOnlyDiagramCard.Visibility = isCustom ? Visibility.Collapsed : Visibility.Visible;
        CustomEditorRoot.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        CustomActionStrip.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        InspectorToggleBtn.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;

        if (isCustom)
        {
            ApplyResponsiveCustomPanes();
            InspectorToggleBtn.Style = (Style)FindResource(_inspectorOpen ? "CompactActivePillButton" : "CompactPillButton");
            var doc = _app.EnsureCustomDiagram();
            if (!ReferenceEquals(_boundDocRef, doc))
            {
                _boundDocRef = doc;
                _customUndo.Clear();
                _customRedo.Clear();
                _customUndoSeqs.Clear();
                _customRedoSeqs.Clear();
                _savedRedoForCancel = null;
                _savedRedoSeqsForCancel = null;
                _evictedUndoForCancel = null;
                _evictedUndoSeqForCancel = null;
                _textUndoCoalesceKey = null;
                ResetGroupRenameSession();
                CustomCanvas.SetDocument(doc, preserveSelection: false);
                Dispatcher.BeginInvoke(FitToWindow, System.Windows.Threading.DispatcherPriority.Loaded);
            }
            else
            {
                CustomCanvas.RefreshVisual();
            }
            ZoomLabel.Text = $"{_customZoom * 100:F0}%";
            SyncToolAndUndoButtons();
            SyncInspector();
        }
        else
        {
            _app.DiagramDetailed = mode == DiagramViewMode.Detailed;
            LiveDiagram.UpdateDiagram(_app.Project, _app.GetCachedEval(), _app.DiagramDetailed, selectedStageIndex: _app.SelectedStageIndex);
            ZoomLabel.Text = $"{_zoom * 100:F0}%";
        }
    }

    private void SyncToolAndUndoButtons()
    {
        var active = (Style)FindResource("SegmentedBtnActive");
        var mini = (Style)FindResource("SegmentedBtn");
        BtnToolSelect.Style = !CustomCanvas.ConnectToolActive ? active : mini;
        BtnToolWire.Style = CustomCanvas.ConnectToolActive ? active : mini;
        int selCnt = CustomCanvas.SelectedNodeIds.Count;
        BtnAlignMenu.IsEnabled = selCnt >= 2;
        MiAlignH.IsEnabled = selCnt >= 2;
        MiAlignV.IsEnabled = selCnt >= 2;
        MiDistH.IsEnabled = selCnt >= 3;
    }

    private void AlignMenu_Click(object s, RoutedEventArgs e)
    {
        if (BtnAlignMenu.ContextMenu != null)
        {
            BtnAlignMenu.ContextMenu.PlacementTarget = BtnAlignMenu;
            BtnAlignMenu.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            BtnAlignMenu.ContextMenu.IsOpen = true;
        }
    }

    private List<CustomDiagramDocument>? _savedRedoForCancel;
    private List<long>? _savedRedoSeqsForCancel;
    private CustomDiagramDocument? _evictedUndoForCancel;
    private long? _evictedUndoSeqForCancel;

    private void PushCustomUndo()
    {
        _textUndoCoalesceKey = null;
        _savedRedoForCancel = _customRedo.Count > 0 ? new List<CustomDiagramDocument>(_customRedo) : null;
        _savedRedoSeqsForCancel = _customRedoSeqs.Count > 0 ? new List<long>(_customRedoSeqs) : null;
        _evictedUndoForCancel = null;
        _evictedUndoSeqForCancel = null;
        _customUndo.Add(CustomCanvas.Document.Clone());
        _customUndoSeqs.Add(_app.NextUndoTimelineSeq());
        if (_customUndo.Count > 40)
        {
            _evictedUndoForCancel = _customUndo[0];
            _evictedUndoSeqForCancel = _customUndoSeqs[0];
            _customUndo.RemoveAt(0);
            _customUndoSeqs.RemoveAt(0);
        }
        _customRedo.Clear();
        _customRedoSeqs.Clear();
        SyncToolAndUndoButtons();
    }

    private void PushCoalescedTextUndo(string key)
    {
        if (_textUndoCoalesceKey == key)
        {
            if (_customUndoSeqs.Count > 0) _customUndoSeqs[^1] = _app.NextUndoTimelineSeq();
            return;
        }
        _textUndoCoalesceKey = key;
        _savedRedoForCancel = null;
        _savedRedoSeqsForCancel = null;
        _evictedUndoForCancel = null;
        _evictedUndoSeqForCancel = null;
        _customUndo.Add(CustomCanvas.Document.Clone());
        _customUndoSeqs.Add(_app.NextUndoTimelineSeq());
        if (_customUndo.Count > 40) { _customUndo.RemoveAt(0); _customUndoSeqs.RemoveAt(0); }
        _customRedo.Clear();
        _customRedoSeqs.Clear();
        SyncToolAndUndoButtons();
    }

    private void PopLastCustomUndo()
    {
        if (_customUndo.Count > 0)
        {
            _customUndo.RemoveAt(_customUndo.Count - 1);
            if (_customUndoSeqs.Count > 0) _customUndoSeqs.RemoveAt(_customUndoSeqs.Count - 1);
        }
        if (_evictedUndoForCancel != null)
        {
            _customUndo.Insert(0, _evictedUndoForCancel);
            _customUndoSeqs.Insert(0, _evictedUndoSeqForCancel ?? 0);
            _evictedUndoForCancel = null;
            _evictedUndoSeqForCancel = null;
        }
        if (_savedRedoForCancel != null)
        {
            _customRedo.Clear();
            _customRedo.AddRange(_savedRedoForCancel);
            _customRedoSeqs.Clear();
            if (_savedRedoSeqsForCancel != null) _customRedoSeqs.AddRange(_savedRedoSeqsForCancel);
            _savedRedoForCancel = null;
            _savedRedoSeqsForCancel = null;
        }
        _textUndoCoalesceKey = null;
        SyncToolAndUndoButtons();
        SyncInspector();
    }

    private void OnCustomDocumentMutated()
    {
        _savedRedoForCancel = null;
        _savedRedoSeqsForCancel = null;
        _evictedUndoForCancel = null;
        _evictedUndoSeqForCancel = null;
        SyncToolAndUndoButtons();
        SyncInspector();
        _app.MarkCustomDiagramDirty(fullNotify: false);
    }

    public bool CanCustomUndo => _customUndo.Count > 0;
    public bool CanCustomRedo => _customRedo.Count > 0;
    internal long TopCustomUndoSeq => _customUndoSeqs.Count > 0 ? _customUndoSeqs[^1] : 0;
    internal long TopCustomRedoSeq => _customRedoSeqs.Count > 0 ? _customRedoSeqs[^1] : 0;

    public bool TryCustomUndo()
    {
        if (_customUndo.Count == 0) return false;
        DoCustomUndo();
        return true;
    }

    public bool TryCustomRedo()
    {
        if (_customRedo.Count == 0) return false;
        DoCustomRedo();
        return true;
    }

    private void DoCustomUndo()
    {
        if (_customUndo.Count == 0) return;
        _textUndoCoalesceKey = null;
        ResetGroupRenameSession();
        _customRedo.Add(CustomCanvas.Document.Clone());
        _customRedoSeqs.Add(_app.NextUndoTimelineSeq());
        if (_customRedo.Count > 40) { _customRedo.RemoveAt(0); if (_customRedoSeqs.Count > 0) _customRedoSeqs.RemoveAt(0); }
        var prev = _customUndo[^1];
        _customUndo.RemoveAt(_customUndo.Count - 1);
        if (_customUndoSeqs.Count > 0) _customUndoSeqs.RemoveAt(_customUndoSeqs.Count - 1);
        _app.Project.CustomDiagram = prev;
        _boundDocRef = prev;
        CustomCanvas.SetDocument(prev, preserveSelection: true);
        SyncToolAndUndoButtons();
        SyncInspector();
        _app.MarkCustomDiagramDirty(fullNotify: false);
    }

    private void DoCustomRedo()
    {
        if (_customRedo.Count == 0) return;
        _textUndoCoalesceKey = null;
        ResetGroupRenameSession();
        _customUndo.Add(CustomCanvas.Document.Clone());
        _customUndoSeqs.Add(_app.NextUndoTimelineSeq());
        if (_customUndo.Count > 40) { _customUndo.RemoveAt(0); if (_customUndoSeqs.Count > 0) _customUndoSeqs.RemoveAt(0); }
        var next = _customRedo[^1];
        _customRedo.RemoveAt(_customRedo.Count - 1);
        if (_customRedoSeqs.Count > 0) _customRedoSeqs.RemoveAt(_customRedoSeqs.Count - 1);
        _app.Project.CustomDiagram = next;
        _boundDocRef = next;
        CustomCanvas.SetDocument(next, preserveSelection: true);
        SyncToolAndUndoButtons();
        SyncInspector();
        _app.MarkCustomDiagramDirty(fullNotify: false);
    }

    // ─── Zoom & Pan (shared cleanly between ReadOnly and Custom Editor) ────────────────────
    private void ApplyZoom(double z, Point? viewportAnchor = null, bool resetScroll = false)
    {
        bool isCustom = _app.DiagramMode == DiagramViewMode.CustomEditor;
        var scroller = isCustom ? CustomScroller : DiagramScroller;
        FrameworkElement canvas = isCustom ? CustomCanvas : LiveDiagram;
        var scale = isCustom ? CustomScale : DiagramScale;

        double oldZoom = isCustom ? _customZoom : _zoom;
        double newZoom = Math.Clamp(Math.Round(z * 100.0) / 100.0, 0.25, 2.50);
        if (Math.Abs(newZoom - oldZoom) < 1e-4)
        {
            if (resetScroll)
            {
                scroller.ScrollToHorizontalOffset(0);
                scroller.ScrollToVerticalOffset(0);
            }
            return;
        }

        bool hasViewport = scroller.ViewportWidth > 1 && scroller.ViewportHeight > 1;
        Point anchorInViewport = viewportAnchor ?? new Point(scroller.ViewportWidth * 0.5, scroller.ViewportHeight * 0.5);
        Point? canvasLocalPt = (!resetScroll && hasViewport)
            ? scroller.TranslatePoint(anchorInViewport, canvas)
            : null;

        if (isCustom) _customZoom = newZoom;
        else _zoom = newZoom;

        scale.ScaleX = newZoom;
        scale.ScaleY = newZoom;
        ZoomLabel.Text = $"{newZoom * 100:F0}%";

        if (resetScroll)
        {
            scroller.UpdateLayout();
            scroller.ScrollToHorizontalOffset(0);
            scroller.ScrollToVerticalOffset(0);
            return;
        }

        if (canvasLocalPt is Point localPt)
        {
            scroller.UpdateLayout();
            Point movedInViewport = canvas.TranslatePoint(localPt, scroller);
            double dx = movedInViewport.X - anchorInViewport.X;
            double dy = movedInViewport.Y - anchorInViewport.Y;
            scroller.ScrollToHorizontalOffset(Math.Clamp(scroller.HorizontalOffset + dx, 0, scroller.ScrollableWidth));
            scroller.ScrollToVerticalOffset(Math.Clamp(scroller.VerticalOffset + dy, 0, scroller.ScrollableHeight));
        }
    }

    private void FitToWindow()
    {
        bool isCustom = _app.DiagramMode == DiagramViewMode.CustomEditor;
        var scroller = isCustom ? CustomScroller : DiagramScroller;
        double vw = scroller.ViewportWidth - 28;
        double vh = scroller.ViewportHeight - 28;
        if (vw <= 20 || vh <= 20) return;

        Size logical;
        if (isCustom)
        {
            var (bw, bh) = CustomDiagramExporter.ComputeBounds(CustomCanvas.Document);
            logical = new Size(bw, bh);
        }
        else
        {
            logical = DiagramCanvas.ComputeLogicalSize(_app.GetCachedEval(), _app.DiagramDetailed);
        }
        double fit = Math.Min(vw / Math.Max(logical.Width, 1), vh / Math.Max(logical.Height, 1));
        ApplyZoom(Math.Clamp(fit, 0.25, 1.35), resetScroll: true);
    }

    private void DiagramScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            DiagramScroller.ScrollToHorizontalOffset(DiagramScroller.HorizontalOffset - e.Delta * 0.8);
            e.Handled = true;
            return;
        }
        double factor = e.Delta > 0 ? 1.12 : 1.0 / 1.12;
        ApplyZoom(_zoom * factor, e.GetPosition(DiagramScroller));
        e.Handled = true;
    }

    private void DiagramScroller_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            if (_app.DiagramDetailed)
            {
                int hitStage = LiveDiagram.HitTestStage(e.GetPosition(LiveDiagram));
                if (hitStage >= 0 && hitStage < _app.Project.Stages.Count)
                {
                    StageEditorDialog.ShowSteppable(_app, hitStage, Window.GetWindow(this));
                    e.Handled = true;
                    return;
                }
            }
            FitToWindow();
            e.Handled = true;
            return;
        }
        if (e.ChangedButton is MouseButton.Left or MouseButton.Middle)
        {
            var pt = e.GetPosition(DiagramScroller);
            if (pt.X <= DiagramScroller.ViewportWidth && pt.Y <= DiagramScroller.ViewportHeight)
            {
                _panning = true;
                _panButton = e.ChangedButton;
                _panStart = pt;
                _panStartH = DiagramScroller.HorizontalOffset;
                _panStartV = DiagramScroller.VerticalOffset;
                DiagramScroller.CaptureMouse();
                DiagramScroller.Cursor = Cursors.SizeAll;
                e.Handled = true;
            }
        }
    }

    private MouseButton _panButton = MouseButton.Left;

    private void DiagramScroller_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        var pt = e.GetPosition(DiagramScroller);
        DiagramScroller.ScrollToHorizontalOffset(_panStartH - (pt.X - _panStart.X));
        DiagramScroller.ScrollToVerticalOffset(_panStartV - (pt.Y - _panStart.Y));
    }

    private void DiagramScroller_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning || e.ChangedButton != _panButton) return;
        var endPt = e.GetPosition(DiagramScroller);
        bool wasClick = _panButton == MouseButton.Left
            && Math.Abs(endPt.X - _panStart.X) < 4.0
            && Math.Abs(endPt.Y - _panStart.Y) < 4.0;
        _panning = false;
        DiagramScroller.ReleaseMouseCapture();
        DiagramScroller.Cursor = Cursors.Hand;
        if (wasClick && _app.DiagramDetailed)
        {
            int hitStage = LiveDiagram.HitTestStage(e.GetPosition(LiveDiagram));
            if (hitStage >= 0 && hitStage < _app.Project.Stages.Count)
            {
                _app.SelectStage(hitStage);
                LiveDiagram.UpdateDiagram(_app.Project, _app.GetCachedEval(), _app.DiagramDetailed, selectedStageIndex: hitStage);
                var st = _app.Project.Stages[hitStage];
                _app.StatusMessage = Pick(
                    $"已选中 S{hitStage + 1} {st.Name}（双击可编辑参数）",
                    $"Selected S{hitStage + 1} {st.Name} (double-click to edit)");
                _app.NotifyShellMeta();
            }
        }
    }

    private void CustomScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            CustomScroller.ScrollToHorizontalOffset(CustomScroller.HorizontalOffset - e.Delta * 0.8);
            e.Handled = true;
            return;
        }
        double factor = e.Delta > 0 ? 1.12 : 1.0 / 1.12;
        ApplyZoom(_customZoom * factor, e.GetPosition(CustomScroller));
        e.Handled = true;
    }

    private void CustomScroller_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            var pt = e.GetPosition(CustomScroller);
            if (pt.X <= CustomScroller.ViewportWidth && pt.Y <= CustomScroller.ViewportHeight)
            {
                _customPanning = true;
                _customPanStart = pt;
                _customPanH = CustomScroller.HorizontalOffset;
                _customPanV = CustomScroller.VerticalOffset;
                CustomScroller.CaptureMouse();
                CustomScroller.Cursor = Cursors.SizeAll;
                e.Handled = true;
            }
        }
    }

    private void CustomScroller_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_customPanning) return;
        var pt = e.GetPosition(CustomScroller);
        CustomScroller.ScrollToHorizontalOffset(_customPanH - (pt.X - _customPanStart.X));
        CustomScroller.ScrollToVerticalOffset(_customPanV - (pt.Y - _customPanStart.Y));
    }

    private void CustomScroller_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_customPanning || e.ChangedButton != MouseButton.Middle) return;
        _customPanning = false;
        CustomScroller.ReleaseMouseCapture();
        CustomScroller.Cursor = Cursors.Arrow;
    }

    // ─── Top Mode & Zoom Buttons ────────────────────────────────────────────────────────────
    private void ModeBrief_Click(object s, RoutedEventArgs e) { _app.DiagramMode = DiagramViewMode.Brief; _app.DiagramDetailed = false; Refresh(); _app.NotifyShellMeta(); }
    private void ModeDetailed_Click(object s, RoutedEventArgs e) { _app.DiagramMode = DiagramViewMode.Detailed; _app.DiagramDetailed = true; Refresh(); _app.NotifyShellMeta(); }
    private void ModeCustom_Click(object s, RoutedEventArgs e) { _app.DiagramMode = DiagramViewMode.CustomEditor; Refresh(); _app.NotifyShellMeta(); }
    private void ZoomOut_Click(object s, RoutedEventArgs e) => ApplyZoom((_app.DiagramMode == DiagramViewMode.CustomEditor ? _customZoom : _zoom) / 1.15);
    private void ZoomIn_Click(object s, RoutedEventArgs e) => ApplyZoom((_app.DiagramMode == DiagramViewMode.CustomEditor ? _customZoom : _zoom) * 1.15);
    private void ZoomReset_Click(object s, RoutedEventArgs e) => ApplyZoom(1.0);
    private void ZoomFit_Click(object s, RoutedEventArgs e) => FitToWindow();

    private void DiagramExportMenu_Click(object s, RoutedEventArgs e)
    {
        if (DiagramExportMenuBtn.ContextMenu != null)
        {
            DiagramExportMenuBtn.ContextMenu.PlacementTarget = DiagramExportMenuBtn;
            DiagramExportMenuBtn.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            DiagramExportMenuBtn.ContextMenu.IsOpen = true;
        }
    }

    // ─── Custom Editor Toolbar Actions ──────────────────────────────────────────────────────
    private void NewBlankDiagram_Click(object sender, RoutedEventArgs e)
    {
        if (CustomCanvas.Document.Nodes.Count > 0)
        {
            var res = ModernMessageDialog.Show(
                Window.GetWindow(this),
                Pick(
                    $"当前自定义画布包含 {CustomCanvas.Document.Nodes.Count} 个元件，新建空白框图将清空现有内容（可通过「撤销」恢复）。是否继续？",
                    $"The current custom canvas has {CustomCanvas.Document.Nodes.Count} blocks. Creating a blank diagram will clear it (Undo can restore it). Continue?"),
                Pick("新建空白框图", "New Blank Diagram"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;
        }
        PushCustomUndo();
        var blank = CustomDiagramEngine.CreateBlank();
        _app.Project.CustomDiagram = blank;
        _boundDocRef = blank;
        CustomCanvas.SetDocument(blank, preserveSelection: false);
        ApplyZoom(1.0, resetScroll: true);
        _app.StatusMessage = Pick("已新建空白原理框图，可从左侧拖入标准射频图标", "Created blank block diagram. Drag standard RF symbols from the left palette.");
        _app.MarkCustomDiagramDirty(fullNotify: true);
    }

    private void ImportFromChain_Click(object sender, RoutedEventArgs e)
    {
        PushCustomUndo();
        var imported = CustomDiagramEngine.ImportFromChain(_app.Project, _app.GetCachedEval());
        _app.Project.CustomDiagram = imported;
        _boundDocRef = imported;
        CustomCanvas.SetDocument(imported, preserveSelection: false);
        FitToWindow();
        _app.StatusMessage = Pick($"已从当前链路导入 {imported.Nodes.Count} 个元件至自由编辑画布", $"Imported {imported.Nodes.Count} blocks from current chain into custom canvas.");
        _app.MarkCustomDiagramDirty(fullNotify: true);
    }

    private void SyncChainParams_Click(object sender, RoutedEventArgs e)
    {
        var doc = CustomCanvas.Document;
        if (doc.Nodes.Count == 0)
        {
            ImportFromChain_Click(sender, e);
            return;
        }
        PushCustomUndo();
        var eval = _app.GetCachedEval();
        var sync = CustomDiagramEngine.SyncLinkedNodesIncremental(doc, _app.Project, eval, addMissingStages: false, removeOrphanNodes: false);
        if (sync.HasTopologyChanges && Window.GetWindow(this) is Window owner && owner.IsLoaded)
        {
            string prompt = Pick(
                $"检测到链路增删变动：新增 {sync.MissingStageIds.Count} 级待补入，已删链路残留 {sync.OrphanNodeIds.Count} 个孤立节点。\n\n是否同时增量补入新增级并清理孤立节点？（现有手工排版与电源/控制模块将原样保留）",
                $"Detected chain topology changes: {sync.MissingStageIds.Count} new stage(s) missing on canvas, {sync.OrphanNodeIds.Count} orphaned block(s) from deleted stages.\n\nIncrementally add missing stages and remove orphaned blocks while preserving manual layout & non-RF blocks?");
            var ans = MessageBox.Show(owner, prompt, Pick("同步链路变动", "Sync Chain Changes"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ans == MessageBoxResult.Yes)
            {
                sync = CustomDiagramEngine.SyncLinkedNodesIncremental(doc, _app.Project, eval, addMissingStages: true, removeOrphanNodes: true);
            }
        }
        if (sync.UpdatedCount == 0 && sync.AddedCount == 0 && sync.RemovedOrphanCount == 0)
        {
            // No linked stage nodes found — roll back unused undo snapshot and restore any saved redo stack
            PopLastCustomUndo();
            _app.StatusMessage = Pick("当前画布未找到关联链路节点（可先「从当前链路导入」）", "No linked chain blocks found on canvas (try Re-import from Current Chain first).");
            _app.Notify();
            return;
        }
        CustomCanvas.RefreshVisual();
        SyncInspector();
        _app.StatusMessage = (sync.AddedCount > 0 || sync.RemovedOrphanCount > 0)
            ? Pick(
                $"已增量同步：更新 {sync.UpdatedCount} 项、新增 {sync.AddedCount} 级、清理 {sync.RemovedOrphanCount} 个孤立节点（手工布局已保留）",
                $"Incremental sync: {sync.UpdatedCount} updated, {sync.AddedCount} added, {sync.RemovedOrphanCount} orphaned removed (manual layout preserved).")
            : Pick(
                $"已增量同步 {sync.UpdatedCount} 个射频链路节点参数（手工布局与电源/控制模块已保留）",
                $"Synced parameters for {sync.UpdatedCount} linked RF chain blocks (manual layout & non-RF blocks preserved).");
        _app.MarkCustomDiagramDirty(fullNotify: true);
    }

    private void RunAutoArrange()
    {
        if (CustomCanvas.Document.Nodes.Count == 0) return;
        PushCustomUndo();
        CustomDiagramEngine.AutoArrange(CustomCanvas.Document);
        CustomCanvas.RefreshVisual();
        FitToWindow();
        _app.StatusMessage = Pick("已一键整理原理框图拓扑排布与正交连线", "Auto-arranged block diagram topology and orthogonal wires.");
        _app.MarkCustomDiagramDirty(fullNotify: true);
    }

    private void AutoArrange_Click(object sender, RoutedEventArgs e) => RunAutoArrange();

    private void ToolSelect_Click(object s, RoutedEventArgs e) { CustomCanvas.ConnectToolActive = false; CustomCanvas.Cursor = Cursors.Arrow; SyncToolAndUndoButtons(); CustomCanvas.InvalidateVisual(); }
    private void ToolWire_Click(object s, RoutedEventArgs e) { CustomCanvas.ConnectToolActive = true; CustomCanvas.Cursor = Cursors.Cross; SyncToolAndUndoButtons(); CustomCanvas.InvalidateVisual(); }

    private void AlignH_Click(object s, RoutedEventArgs e)
    {
        if (CustomCanvas.SelectedNodeIds.Count < 2) return;
        PushCustomUndo();
        CustomDiagramEngine.AlignHorizontalCenter(CustomCanvas.Document, CustomCanvas.SelectedNodeIds);
        CustomDiagramEngine.RefitAutoFitGroups(CustomCanvas.Document);
        CustomCanvas.RefreshVisual();
        _app.MarkCustomDiagramDirty();
    }

    private void AlignV_Click(object s, RoutedEventArgs e)
    {
        if (CustomCanvas.SelectedNodeIds.Count < 2) return;
        PushCustomUndo();
        CustomDiagramEngine.AlignVerticalCenter(CustomCanvas.Document, CustomCanvas.SelectedNodeIds);
        CustomDiagramEngine.RefitAutoFitGroups(CustomCanvas.Document);
        CustomCanvas.RefreshVisual();
        _app.MarkCustomDiagramDirty();
    }

    private void DistH_Click(object s, RoutedEventArgs e)
    {
        if (CustomCanvas.SelectedNodeIds.Count < 3) return;
        PushCustomUndo();
        CustomDiagramEngine.DistributeHorizontally(CustomCanvas.Document, CustomCanvas.SelectedNodeIds);
        CustomDiagramEngine.RefitAutoFitGroups(CustomCanvas.Document);
        CustomCanvas.RefreshVisual();
        _app.MarkCustomDiagramDirty();
    }
}
