using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

/// <summary>
/// Interactive CAD-style vector block diagram canvas:
/// drag/drop preset RF symbols, multi-select marquee, snap-to-grid, live alignment guides,
/// direct port-to-port orthogonal wiring, right-click context actions, and 2x Retina PNG/Clipboard export.
/// </summary>
public sealed partial class CustomDiagramCanvas : FrameworkElement
{
    public const string DragSymbolFormat = "RFPlanner.CustomDiagramSymbolKind";

    private CustomDiagramDocument _doc = CustomDiagramEngine.CreateBlank();
    private readonly HashSet<string> _selectedNodeIds = new();
    private string? _selectedWireId;
    private string? _selectedGroupId;
    private string? _hoveredNodeId;
    private DiagramPortSide? _hoveredPort;
    private string? _hoveredWireId;
    private string? _hoveredGroupId;

    private enum GroupResizeHandle { None, N, S, E, W, NW, NE, SW, SE }

    // Drag / Marquee / Wire / Group-Container transient state
    private bool _isDraggingNodes;
    private bool _dragMoved;
    private Point _dragStartMouse;
    private Dictionary<string, (double X, double Y, string Group)> _dragStartPos = new();
    private double? _guideX;
    private double? _guideY;

    private bool _isDraggingGroup;
    private string? _pendingIsolateNodeId;
    private bool _groupDragMoved;
    private GroupResizeHandle _activeResizeHandle = GroupResizeHandle.None;
    private string? _activeGroupId;
    private (double X, double Y, double W, double H) _groupStartRect;
    private bool _groupStartAutoFit;
    private bool _groupDragDetached;
    private Dictionary<string, (double X, double Y)> _groupMemberStartPos = new();
    public bool HasActiveTransientOp =>
        _isDraggingNodes || _isDraggingGroup || _activeResizeHandle != GroupResizeHandle.None || _isWiring || _isMarquee;

    private bool _isMarquee;
    private Point _marqueeStart;
    private Point _marqueeCurrent;

    private bool _isWiring;
    private string? _wireFromId;
    private DiagramPortSide _wireFromPort;
    private Point _wireCurrentPt;
    private string? _wireSnapTargetId;
    private DiagramPortSide _wireSnapTargetPort;

    private Size _logicalSize = new(1240, 680);

    public bool ConnectToolActive { get; set; }
    public CustomDiagramDocument Document => _doc;
    public IReadOnlyCollection<string> SelectedNodeIds => _selectedNodeIds;
    public string? SelectedWireId => _selectedWireId;
    public string? SelectedGroupId => _selectedGroupId;
    public Size LogicalDiagramSize => _logicalSize;

    public event Action? SelectionChanged;
    public event Action? BeforeMutate;
    public event Action<string>? BeforeCoalescedMutate;
    public event Action? CancelMutate;
    public event Action? DocumentMutated;
    public event Action<string>? NodeDoubleClicked;
    public event Action<string>? GroupDoubleClicked;
    public event Action? AutoArrangeRequested;
    public event Action? UndoRequested;
    public event Action? RedoRequested;

    private static readonly Typeface YaHei = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface YaHeiBold = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Segoe = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SegoeBold = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static readonly SolidColorBrush BgBrush = Freeze(Color.FromRgb(0xF8, 0xFA, 0xFC));
    private static readonly SolidColorBrush DarkBgBrush = Freeze(Color.FromRgb(0x0F, 0x14, 0x1D));
    private static readonly SolidColorBrush DarkSheetBrush = Freeze(Color.FromRgb(0x15, 0x1B, 0x26));
    private static readonly SolidColorBrush DarkNodeBrush = Freeze(Color.FromRgb(0x1C, 0x24, 0x33));
    private static readonly SolidColorBrush DotBrush = Freeze(Color.FromRgb(0xCB, 0xD5, 0xE1));
    private static readonly SolidColorBrush DarkDotBrush = Freeze(Color.FromRgb(0x33, 0x41, 0x55));
    private static readonly SolidColorBrush PrimaryInk = Freeze(Color.FromRgb(0x0F, 0x17, 0x2A));
    private static readonly SolidColorBrush DarkPrimaryInk = Freeze(Color.FromRgb(0xF1, 0xF5, 0xF9));
    private static readonly SolidColorBrush SecondaryInk = Freeze(Color.FromRgb(0x47, 0x55, 0x69));
    private static readonly SolidColorBrush DarkSecondaryInk = Freeze(Color.FromRgb(0xCB, 0xD5, 0xE1));
    private static readonly SolidColorBrush MutedInk = Freeze(Color.FromRgb(0x64, 0x74, 0x8B));
    private static readonly SolidColorBrush DarkMutedInk = Freeze(Color.FromRgb(0x94, 0xA3, 0xB8));
    private static readonly SolidColorBrush AccentBrush = Freeze(Color.FromRgb(0x02, 0x84, 0xC7));
    private static readonly SolidColorBrush DarkAccentBrush = Freeze(Color.FromRgb(0x38, 0xBD, 0xF8));
    private static readonly SolidColorBrush SelectFillBrush = Freeze(Color.FromArgb(24, 0x02, 0x84, 0xC7));
    private static readonly SolidColorBrush PortFillBrush = Freeze(Color.FromRgb(0xE0, 0xF2, 0xFE));
    private static readonly SolidColorBrush DarkPortFillBrush = Freeze(Color.FromRgb(0x1E, 0x3A, 0x5F));
    private static readonly SolidColorBrush GroupBgBrush = Freeze(Color.FromArgb(145, 0xF1, 0xF5, 0xF9));
    private static readonly SolidColorBrush DarkGroupBgBrush = Freeze(Color.FromArgb(120, 0x1E, 0x29, 0x3B));
    private static readonly SolidColorBrush DarkGroupBlueBg = Freeze(Color.FromArgb(46, 0x38, 0xBD, 0xF8));
    private static readonly SolidColorBrush DarkGroupGreenBg = Freeze(Color.FromArgb(46, 0x22, 0xC5, 0x5E));
    private static readonly SolidColorBrush DarkGroupVioletBg = Freeze(Color.FromArgb(46, 0xA8, 0x55, 0xF7));
    private static readonly SolidColorBrush DarkGroupAmberBg = Freeze(Color.FromArgb(46, 0xF5, 0x9E, 0x0B));
    private static readonly SolidColorBrush DarkGroupRedBg = Freeze(Color.FromArgb(46, 0xEF, 0x44, 0x44));
    private static readonly SolidColorBrush DarkGroupTealBg = Freeze(Color.FromArgb(46, 0x14, 0xB8, 0xA6));
    private static readonly SolidColorBrush DarkGroupIndigoBg = Freeze(Color.FromArgb(46, 0x63, 0x66, 0xF1));
    private static readonly SolidColorBrush DarkGroupRoseBg = Freeze(Color.FromArgb(46, 0xF4, 0x3F, 0x5E));
    private static readonly SolidColorBrush DarkGroupEmeraldBg = Freeze(Color.FromArgb(46, 0x10, 0xB9, 0x81));
    private static readonly SolidColorBrush DarkGroupBlueFg = Freeze(Color.FromRgb(0x7D, 0xD3, 0xFC));
    private static readonly SolidColorBrush DarkGroupGreenFg = Freeze(Color.FromRgb(0x86, 0xEF, 0xAC));
    private static readonly SolidColorBrush DarkGroupVioletFg = Freeze(Color.FromRgb(0xD8, 0xB4, 0xFE));
    private static readonly SolidColorBrush DarkGroupAmberFg = Freeze(Color.FromRgb(0xFC, 0xD3, 0x4D));
    private static readonly SolidColorBrush DarkGroupRedFg = Freeze(Color.FromRgb(0xFC, 0xA5, 0xA5));
    private static readonly SolidColorBrush DarkGroupTealFg = Freeze(Color.FromRgb(0x5E, 0xEA, 0xD4));
    private static readonly SolidColorBrush DarkGroupIndigoFg = Freeze(Color.FromRgb(0xA5, 0xB4, 0xFC));
    private static readonly SolidColorBrush DarkGroupRoseFg = Freeze(Color.FromRgb(0xFD, 0xA4, 0xAF));
    private static readonly SolidColorBrush DarkGroupEmeraldFg = Freeze(Color.FromRgb(0x6E, 0xE7, 0xB7));
    private static readonly SolidColorBrush DarkLabelPillBg = Freeze(Color.FromArgb(236, 0x18, 0x20, 0x2E));
    private static readonly SolidColorBrush DarkNoteBgBrush = Freeze(Color.FromRgb(0x33, 0x27, 0x12));
    private static readonly SolidColorBrush DarkNoteFgBrush = Freeze(Color.FromRgb(0xFD, 0xE6, 0x8A));
    private static readonly SolidColorBrush DarkPortInBg = Freeze(Color.FromRgb(0x17, 0x25, 0x54));
    private static readonly SolidColorBrush DarkPortInFg = Freeze(Color.FromRgb(0x93, 0xC5, 0xFD));
    private static readonly SolidColorBrush DarkPortOutBg = Freeze(Color.FromRgb(0x12, 0x30, 0x22));
    private static readonly SolidColorBrush DarkPortOutFg = Freeze(Color.FromRgb(0x86, 0xEF, 0xAC));
    private static readonly SolidColorBrush DarkSubBlockBg = Freeze(Color.FromRgb(0x14, 0x27, 0x3A));
    private static readonly Pen DarkSheetBorderPen = FreezePen(Color.FromRgb(0x28, 0x34, 0x47), 1.2);
    private static readonly Pen DarkNodeBorderPen = FreezePen(Color.FromRgb(0x3B, 0x4B, 0x63), 1.25);
    private static readonly Pen DarkWireRfPen = FreezePen(Color.FromRgb(0x94, 0xA3, 0xB8), 1.9);
    private static readonly SolidColorBrush GroupBlueBg = Freeze(Color.FromArgb(150, 0xE0, 0xF2, 0xFE));
    private static readonly SolidColorBrush GroupGreenBg = Freeze(Color.FromArgb(150, 0xDC, 0xFC, 0xE7));
    private static readonly SolidColorBrush GroupVioletBg = Freeze(Color.FromArgb(150, 0xED, 0xE9, 0xFE));
    private static readonly SolidColorBrush GroupAmberBg = Freeze(Color.FromArgb(150, 0xFE, 0xF3, 0xC7));
    private static readonly SolidColorBrush GroupRedBg = Freeze(Color.FromArgb(150, 0xFE, 0xE2, 0xE2));
    private static readonly SolidColorBrush GroupTealBg = Freeze(Color.FromArgb(150, 0xCC, 0xFB, 0xF1));
    private static readonly SolidColorBrush GroupIndigoBg = Freeze(Color.FromArgb(150, 0xE0, 0xE7, 0xFF));
    private static readonly SolidColorBrush GroupRoseBg = Freeze(Color.FromArgb(150, 0xFF, 0xE4, 0xE6));
    private static readonly SolidColorBrush GroupEmeraldBg = Freeze(Color.FromArgb(150, 0xD1, 0xFA, 0xE5));
    private static readonly SolidColorBrush GroupBlueFg = Freeze(Color.FromRgb(0x03, 0x69, 0xA1));
    private static readonly SolidColorBrush GroupGreenFg = Freeze(Color.FromRgb(0x15, 0x80, 0x3D));
    private static readonly SolidColorBrush GroupVioletFg = Freeze(Color.FromRgb(0x6D, 0x28, 0xD9));
    private static readonly SolidColorBrush GroupAmberFg = Freeze(Color.FromRgb(0xB4, 0x53, 0x09));
    private static readonly SolidColorBrush GroupRedFg = Freeze(Color.FromRgb(0xB9, 0x1C, 0x1C));
    private static readonly SolidColorBrush GroupTealFg = Freeze(Color.FromRgb(0x0F, 0x76, 0x6E));
    private static readonly SolidColorBrush GroupIndigoFg = Freeze(Color.FromRgb(0x43, 0x38, 0xCA));
    private static readonly SolidColorBrush GroupRoseFg = Freeze(Color.FromRgb(0xBE, 0x12, 0x3C));
    private static readonly SolidColorBrush GroupEmeraldFg = Freeze(Color.FromRgb(0x04, 0x78, 0x57));
    private static readonly Pen GroupBluePen = FreezePen(Color.FromRgb(0x7D, 0xD3, 0xFC), 1.35, [6, 4]);
    private static readonly Pen GroupGreenPen = FreezePen(Color.FromRgb(0x86, 0xEF, 0xAC), 1.35, [6, 4]);
    private static readonly Pen GroupVioletPen = FreezePen(Color.FromRgb(0xC4, 0xB5, 0xFD), 1.35, [6, 4]);
    private static readonly Pen GroupAmberPen = FreezePen(Color.FromRgb(0xFC, 0xD3, 0x4D), 1.35, [6, 4]);
    private static readonly Pen GroupRedPen = FreezePen(Color.FromRgb(0xFC, 0xA5, 0xA5), 1.35, [6, 4]);
    private static readonly Pen GroupTealPen = FreezePen(Color.FromRgb(0x5E, 0xEA, 0xD4), 1.35, [6, 4]);
    private static readonly Pen GroupIndigoPen = FreezePen(Color.FromRgb(0xA5, 0xB4, 0xFC), 1.35, [6, 4]);
    private static readonly Pen GroupRosePen = FreezePen(Color.FromRgb(0xFD, 0xA4, 0xAF), 1.35, [6, 4]);
    private static readonly Pen GroupEmeraldPen = FreezePen(Color.FromRgb(0x6E, 0xE7, 0xB7), 1.35, [6, 4]);
    private static readonly Pen GroupSelectPen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 2.0, [6, 3]);
    private static readonly Pen GroupHoverPen = FreezePen(Color.FromRgb(0x38, 0xBD, 0xF8), 1.6, [6, 4]);
    private static readonly SolidColorBrush LabelPillBg = Freeze(Color.FromArgb(236, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush NoteBgBrush = Freeze(Color.FromRgb(0xFF, 0xFB, 0xEB));
    private static readonly SolidColorBrush NoteFgBrush = Freeze(Color.FromRgb(0x78, 0x35, 0x0F));
    private static readonly SolidColorBrush PortInBg = Freeze(Color.FromRgb(0xEF, 0xF6, 0xFF));
    private static readonly SolidColorBrush PortInFg = Freeze(Color.FromRgb(0x1D, 0x4E, 0xD8));
    private static readonly SolidColorBrush PortOutBg = Freeze(Color.FromRgb(0xF0, 0xFD, 0xF4));
    private static readonly SolidColorBrush PortOutFg = Freeze(Color.FromRgb(0x15, 0x80, 0x3D));
    private static readonly SolidColorBrush SubBlockBg = Freeze(Color.FromRgb(0xF0, 0xF9, 0xFF));

    private static readonly Pen SheetBorderPen = FreezePen(Color.FromRgb(0xE2, 0xE8, 0xF0), 1.2);
    private static readonly Pen NodeBorderPen = FreezePen(Color.FromRgb(0xCB, 0xD5, 0xE1), 1.25);
    private static readonly Pen NodeHoverPen = FreezePen(Color.FromRgb(0x38, 0xBD, 0xF8), 1.6);
    private static readonly Pen NodeSelectPen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 2.0);
    private static readonly Pen GroupBorderPen = FreezePen(Color.FromRgb(0x94, 0xA3, 0xB8), 1.2, [6, 4]);
    private static readonly Pen GuidePen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 1.0, [4, 3]);
    private static readonly Pen MarqueePen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 1.1, [4, 3]);
    private static readonly Pen PortPen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 1.5);
    private static readonly Pen WireRfPen = FreezePen(Color.FromRgb(0x33, 0x41, 0x55), 1.9);
    private static readonly Pen WireLoPen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 1.8, [6, 4]);
    private static readonly Pen DarkWireLoPen = FreezePen(Color.FromRgb(0x38, 0xBD, 0xF8), 1.8, [6, 4]);
    private static readonly Pen WireCtrlPen = FreezePen(Color.FromRgb(0xD9, 0x77, 0x06), 1.6, [3, 3]);
    private static readonly Pen DarkWireCtrlPen = FreezePen(Color.FromRgb(0xFB, 0xBF, 0x24), 1.6, [3, 3]);
    private static readonly Pen WirePowerPen = FreezePen(Color.FromRgb(0xDC, 0x26, 0x26), 2.1);
    private static readonly Pen DarkWirePowerPen = FreezePen(Color.FromRgb(0xF8, 0x71, 0x71), 2.1);
    private static readonly Pen WireSelectPen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 2.8);
    private static readonly Pen DarkWireSelectPen = FreezePen(Color.FromRgb(0x38, 0xBD, 0xF8), 2.8);
    private static readonly Pen WirePreviewPen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 1.8, [5, 3]);
    private static readonly Pen NoteBorderPen = FreezePen(Color.FromRgb(0xFC, 0xD3, 0x4D), 1.2);
    private static readonly Pen PortInPen = FreezePen(Color.FromRgb(0x3B, 0x82, 0xF6), 1.6);
    private static readonly Pen PortOutPen = FreezePen(Color.FromRgb(0x16, 0xA3, 0x4A), 1.6);
    private static readonly Pen SubBlockPen = FreezePen(Color.FromRgb(0x02, 0x84, 0xC7), 1.6);

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private static Pen FreezePen(Color c, double w, double[]? dashes = null)
    {
        var p = new Pen(Freeze(c), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dashes != null) p.DashStyle = new DashStyle(dashes, 0);
        p.Freeze();
        return p;
    }

    public CustomDiagramCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        AllowDrop = true;
        SnapsToDevicePixels = true;
        ContextMenu = BuildContextMenu();
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;

        DragOver += OnCanvasDragOver;
        Drop += OnCanvasDrop;
        MouseLeftButtonDown += OnCanvasMouseDown;
        MouseRightButtonDown += OnCanvasRightMouseDown;
        MouseMove += OnCanvasMouseMove;
        MouseLeftButtonUp += OnCanvasMouseUp;
        MouseLeave += (_, _) =>
        {
            if (!_isDraggingNodes && !_isWiring && !_isMarquee && !_isDraggingGroup && _activeResizeHandle == GroupResizeHandle.None)
            {
                _hoveredNodeId = null;
                _hoveredPort = null;
                _hoveredWireId = null;
                _hoveredGroupId = null;
                InvalidateVisual();
            }
        };
        LostMouseCapture += (_, _) => CancelTransientOps(revertInProgress: true);
        KeyDown += OnCanvasKeyDown;
    }

    public void SetDocument(CustomDiagramDocument doc, bool preserveSelection = false)
    {
        CancelTransientOps(revertInProgress: false);
        CustomDiagramEngine.EnsureExplicitGroups(doc);
        _doc = doc;
        if (!preserveSelection)
        {
            _selectedNodeIds.Clear();
            _selectedWireId = null;
            _selectedGroupId = null;
        }
        else
        {
            var validNodes = doc.Nodes.Select(n => n.Id).ToHashSet();
            _selectedNodeIds.RemoveWhere(id => !validNodes.Contains(id));
            if (_selectedWireId != null && !doc.Wires.Any(w => w.Id == _selectedWireId))
                _selectedWireId = null;
            if (_selectedGroupId != null && !doc.Groups.Any(g => g.Id == _selectedGroupId))
                _selectedGroupId = null;
        }
        UpdateCanvasSize();
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void RefreshVisual()
    {
        UpdateCanvasSize();
        InvalidateVisual();
    }

    public void UpdateCanvasSize()
    {
        double w = 1240.0, h = 680.0;
        if (_doc.Nodes.Count > 0)
        {
            w = Math.Max(w, _doc.Nodes.Max(n => n.X + n.Width) + 220.0);
            h = Math.Max(h, _doc.Nodes.Max(n => n.Y + n.Height) + 180.0);
        }
        if (_doc.Groups.Count > 0)
        {
            w = Math.Max(w, _doc.Groups.Max(g => g.X + g.Width) + 220.0);
            h = Math.Max(h, _doc.Groups.Max(g => g.Y + g.Height) + 180.0);
        }
        _logicalSize = new Size(w, h);
        Width = w;
        Height = h;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize) => _logicalSize;

    private DiagramGroupBox? FindContainingGroup(double cx, double cy, string? excludeGroupTitle = null)
    {
        if (!_doc.ShowGroups || _doc.Groups.Count == 0) return null;
        DiagramGroupBox? best = null;
        double bestArea = double.PositiveInfinity;
        foreach (var g in _doc.Groups)
        {
            if (!string.IsNullOrWhiteSpace(excludeGroupTitle)
                && string.Equals(g.Title?.Trim(), excludeGroupTitle.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;
            if (cx >= g.X && cx <= g.X + g.Width && cy >= g.Y && cy <= g.Y + g.Height)
            {
                double area = g.Width * g.Height;
                if (area < bestArea) { bestArea = area; best = g; }
            }
        }
        return best;
    }

    private DiagramGroupBox? FindGroupByTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title) || _doc.Groups.Count == 0) return null;
        string trimmed = title.Trim();
        return _doc.Groups.FirstOrDefault(g => string.Equals(g.Title?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private void SyncNodeGroupMembership(DiagramNode node, bool allowAutoFitDetach = false)
    {
        if (_doc.Groups.Count == 0) return;
        double cx = node.X + node.Width * 0.5;
        double cy = node.Y + node.Height * 0.5;

        if (!allowAutoFitDetach && !string.IsNullOrWhiteSpace(node.Group))
        {
            var currentBox = FindGroupByTitle(node.Group);
            if (currentBox != null && currentBox.AutoFit)
            {
                // If user dragged this member into another distinct partition box, transfer cleanly!
                var other = FindContainingGroup(cx, cy, excludeGroupTitle: currentBox.Title);
                if (other != null)
                    node.Group = other.Title;
                return;
            }
        }

        var host = FindContainingGroup(cx, cy);
        node.Group = host?.Title ?? "";
    }

    public DiagramGroupBox AddGroupBox(string? title = null, string colorKey = "blue")
    {
        BeforeMutate?.Invoke();
        _doc.ShowGroups = true;

        double gx, gy, gw, gh;
        if (_selectedNodeIds.Count > 0)
        {
            var sel = _doc.Nodes.Where(n => _selectedNodeIds.Contains(n.Id)).ToList();
            gx = Math.Round(sel.Min(n => n.X) - 20.0);
            gy = Math.Round(sel.Min(n => n.Y) - 32.0);
            gw = Math.Round(Math.Max(sel.Max(n => n.X + n.Width) + 20.0 - gx, 180.0));
            gh = Math.Round(Math.Max(sel.Max(n => n.Y + n.Height) + 18.0 - gy, 120.0));
        }
        else if (_doc.Groups.Count > 0)
        {
            var last = _doc.Groups[^1];
            gx = Math.Round(last.X + last.Width + 32.0);
            gy = last.Y;
            gw = 280.0;
            gh = 148.0;
            if (gx + gw > 1180.0)
            {
                gx = 60.0;
                gy = Math.Round(_doc.Groups.Max(g => g.Y + g.Height) + 40.0);
            }
        }
        else
        {
            gx = 80.0;
            gy = 110.0;
            gw = 320.0;
            gh = 156.0;
        }

        string finalTitle = !string.IsNullOrWhiteSpace(title)
            ? DeduplicateGroupTitle(title.Trim())
            : GenerateUniqueGroupTitle();

        var box = new DiagramGroupBox
        {
            Id = GenerateId("g"),
            Title = finalTitle,
            X = Math.Max(gx, 32.0),
            Y = Math.Max(gy, 84.0),
            Width = gw,
            Height = gh,
            ColorKey = colorKey
        };
        _doc.Groups.Add(box);

        // Assign nodes currently inside this new group box to it
        foreach (var n in _doc.Nodes)
        {
            double cx = n.X + n.Width * 0.5;
            double cy = n.Y + n.Height * 0.5;
            if (cx >= box.X && cx <= box.X + box.Width && cy >= box.Y && cy <= box.Y + box.Height)
                n.Group = box.Title;
        }

        _selectedNodeIds.Clear();
        _selectedWireId = null;
        _selectedGroupId = box.Id;
        UpdateCanvasSize();
        InvalidateVisual();
        SelectionChanged?.Invoke();
        DocumentMutated?.Invoke();
        return box;
    }

    public DiagramNode AddSymbolNode(DiagramSymbolKind sym, double? centerX = null, double? centerY = null)
    {
        BeforeMutate?.Invoke();
        var meta = DiagramSymbolCatalog.Get(sym);
        double x, y;
        DiagramGroupBox? targetGroup = null;
        if (centerX.HasValue && centerY.HasValue)
        {
            x = centerX.Value - meta.DefaultWidth * 0.5;
            y = centerY.Value - meta.DefaultHeight * 0.5;
            targetGroup = FindContainingGroup(centerX.Value, centerY.Value);
        }
        else if (_selectedGroupId != null && _doc.Groups.FirstOrDefault(g => g.Id == _selectedGroupId) is DiagramGroupBox selBox)
        {
            // Selected a subsystem group box -> place the new device directly INSIDE that group box!
            targetGroup = selBox;
            var inside = _doc.Nodes.Where(n =>
            {
                double ncx = n.X + n.Width * 0.5, ncy = n.Y + n.Height * 0.5;
                return ncx >= selBox.X && ncx <= selBox.X + selBox.Width && ncy >= selBox.Y && ncy <= selBox.Y + selBox.Height;
            }).ToList();
            if (inside.Count > 0)
            {
                var rightmost = inside.OrderByDescending(n => n.X + n.Width).First();
                x = rightmost.X + rightmost.Width + 36.0;
                y = rightmost.Y + (rightmost.Height - meta.DefaultHeight) * 0.5;
            }
            else
            {
                x = selBox.X + 24.0;
                y = selBox.Y + 34.0 + Math.Max(0.0, (selBox.Height - 52.0 - meta.DefaultHeight) * 0.5);
            }
        }
        else if (_selectedNodeIds.Count == 1 && _doc.Nodes.FirstOrDefault(n => n.Id == _selectedNodeIds.First()) is DiagramNode anchor)
        {
            x = anchor.X + anchor.Width + 56.0;
            y = anchor.Y + (anchor.Height - meta.DefaultHeight) * 0.5;
            targetGroup = FindContainingGroup(x + meta.DefaultWidth * 0.5, y + meta.DefaultHeight * 0.5);
        }
        else if (_doc.Nodes.Count > 0)
        {
            var rightmost = _doc.Nodes.OrderByDescending(n => n.X).First();
            x = rightmost.X + rightmost.Width + 56.0;
            y = rightmost.Y + (rightmost.Height - meta.DefaultHeight) * 0.5;
            if (x > 1060.0)
            {
                x = 80.0;
                y = _doc.Nodes.Max(n => n.Y + n.Height) + 60.0;
            }
        }
        else
        {
            x = 120.0;
            y = 180.0;
        }

        if (_doc.SnapToGrid)
        {
            double cx = CustomDiagramEngine.Snap(Math.Max(x + meta.DefaultWidth * 0.5, 80.0));
            double cy = CustomDiagramEngine.Snap(Math.Max(y + meta.DefaultHeight * 0.5, 140.0));
            x = Math.Round(cx - meta.DefaultWidth * 0.5);
            y = Math.Round(cy - meta.DefaultHeight * 0.5);
        }
        x = Math.Max(20.0, Math.Round(x));
        y = Math.Max(targetGroup is { AutoFit: true } ? 108.0 : 80.0, Math.Round(y));

        // Auto-expand target group box smoothly if the newly added device extends past its right/bottom edge
        if (targetGroup != null)
        {
            if (x + meta.DefaultWidth + 20.0 > targetGroup.X + targetGroup.Width)
                targetGroup.Width = Math.Round(x + meta.DefaultWidth + 20.0 - targetGroup.X);
            if (y + meta.DefaultHeight + 18.0 > targetGroup.Y + targetGroup.Height)
                targetGroup.Height = Math.Round(y + meta.DefaultHeight + 18.0 - targetGroup.Y);
        }

        var node = new DiagramNode
        {
            Id = GenerateId("n"),
            Symbol = sym,
            Title = meta.DefaultTitle,
            Subtitle = meta.DefaultSubtitle,
            Group = targetGroup?.Title ?? "",
            Width = meta.DefaultWidth,
            Height = meta.DefaultHeight,
            X = x,
            Y = y
        };
        _doc.Nodes.Add(node);
        CustomDiagramEngine.RefitAutoFitGroups(_doc);
        _selectedNodeIds.Clear();
        _selectedNodeIds.Add(node.Id);
        _selectedWireId = null;
        _selectedGroupId = null;
        UpdateCanvasSize();
        InvalidateVisual();
        SelectionChanged?.Invoke();
        DocumentMutated?.Invoke();
        return node;
    }

    private string GenerateUniqueGroupTitle()
    {
        int n = Math.Max(_doc.Groups.Count + 1, 1);
        while (true)
        {
            string candidate = Pick($"子系统分区 {n}", $"Subsystem Region {n}");
            if (!_doc.Groups.Any(g => string.Equals(g.Title?.Trim(), candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
            n++;
        }
    }

    private string DeduplicateGroupTitle(string baseTitle)
    {
        string clean = string.IsNullOrWhiteSpace(baseTitle) ? Pick("子系统分区", "Subsystem Region") : baseTitle.Trim();
        if (!_doc.Groups.Any(g => string.Equals(g.Title?.Trim(), clean, StringComparison.OrdinalIgnoreCase)))
            return clean;
        for (int n = 2; ; n++)
        {
            string candidate = $"{clean} ({n})";
            if (!_doc.Groups.Any(g => string.Equals(g.Title?.Trim(), candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
    }

    public void DuplicateSelection()
    {
        if (_selectedGroupId != null && _doc.Groups.FirstOrDefault(g => g.Id == _selectedGroupId) is DiagramGroupBox selBox)
        {
            BeforeMutate?.Invoke();
            var copy = selBox.Clone();
            copy.Id = GenerateId("g");
            copy.Title = DeduplicateGroupTitle(Pick($"{selBox.Title} (副本)", $"{selBox.Title} (Copy)"));
            copy.X += 40.0;
            copy.Y += 40.0;
            _doc.Groups.Add(copy);
            _selectedGroupId = copy.Id;
            UpdateCanvasSize();
            InvalidateVisual();
            SelectionChanged?.Invoke();
            DocumentMutated?.Invoke();
            return;
        }
        if (_selectedNodeIds.Count == 0) return;
        BeforeMutate?.Invoke();
        var srcNodes = _doc.Nodes.Where(n => _selectedNodeIds.Contains(n.Id)).ToList();
        var idMap = new Dictionary<string, string>();
        var newIds = new HashSet<string>();

        foreach (var src in srcNodes)
        {
            var copy = src.Clone();
            copy.Id = GenerateId("n");
            copy.StageId = null;
            copy.UnlinkedFromChain = true;
            copy.X += 40.0;
            copy.Y += 40.0;
            _doc.Nodes.Add(copy);
            idMap[src.Id] = copy.Id;
            newIds.Add(copy.Id);
        }
        foreach (var w in _doc.Wires.ToList())
        {
            if (idMap.TryGetValue(w.FromNodeId, out var nf) && idMap.TryGetValue(w.ToNodeId, out var nt))
            {
                var wc = w.Clone();
                wc.Id = GenerateId("w");
                wc.FromNodeId = nf;
                wc.ToNodeId = nt;
                _doc.Wires.Add(wc);
            }
        }

        CustomDiagramEngine.RefitAutoFitGroups(_doc);
        _selectedNodeIds.Clear();
        foreach (var id in newIds) _selectedNodeIds.Add(id);
        _selectedWireId = null;
        UpdateCanvasSize();
        InvalidateVisual();
        SelectionChanged?.Invoke();
        DocumentMutated?.Invoke();
    }

    public void DeleteSelection()
    {
        if (_selectedNodeIds.Count == 0 && _selectedWireId == null && _selectedGroupId == null) return;
        BeforeMutate?.Invoke();
        if (_selectedGroupId != null)
        {
            var box = _doc.Groups.FirstOrDefault(g => g.Id == _selectedGroupId);
            if (box != null)
            {
                string removedTitle = box.Title.Trim();
                _doc.Groups.Remove(box);
                // Detach member nodes' group tag only if no surviving group box shares the same title!
                bool titleStillExists = _doc.Groups.Any(g => string.Equals(g.Title?.Trim(), removedTitle, StringComparison.OrdinalIgnoreCase));
                if (!titleStillExists)
                {
                    foreach (var n in _doc.Nodes)
                        if (string.Equals(n.Group?.Trim(), removedTitle, StringComparison.OrdinalIgnoreCase))
                            n.Group = "";
                }
            }
            _selectedGroupId = null;
        }
        if (_selectedWireId != null)
        {
            _doc.Wires.RemoveAll(w => w.Id == _selectedWireId);
            _selectedWireId = null;
        }
        if (_selectedNodeIds.Count > 0)
        {
            _doc.Nodes.RemoveAll(n => _selectedNodeIds.Contains(n.Id));
            _doc.Wires.RemoveAll(w => _selectedNodeIds.Contains(w.FromNodeId) || _selectedNodeIds.Contains(w.ToNodeId));
            _selectedNodeIds.Clear();
            CustomDiagramEngine.RefitAutoFitGroups(_doc);
        }
        UpdateCanvasSize();
        InvalidateVisual();
        SelectionChanged?.Invoke();
        DocumentMutated?.Invoke();
    }

    public void SelectSingleNode(string nodeId)
    {
        _selectedNodeIds.Clear();
        if (_doc.Nodes.Any(n => n.Id == nodeId))
            _selectedNodeIds.Add(nodeId);
        _selectedWireId = null;
        _selectedGroupId = null;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void SelectAllNodes()
    {
        _selectedNodeIds.Clear();
        foreach (var n in _doc.Nodes) _selectedNodeIds.Add(n.Id);
        _selectedWireId = null;
        _selectedGroupId = null;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        if (_selectedNodeIds.Count == 0 && _selectedWireId == null && _selectedGroupId == null) return;
        _selectedNodeIds.Clear();
        _selectedWireId = null;
        _selectedGroupId = null;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    private static void RefreshContextMenuHeaders(
        MenuItem miDup, MenuItem miFlip, MenuItem miAlignH, MenuItem miAlignV, MenuItem miDistH,
        MenuItem miNewGrp, MenuItem miFitGrp, MenuItem miDel, MenuItem miAuto, MenuItem miSelAll)
    {
        miDup.Header = Pick("复制所选元件 (Ctrl+D)", "Duplicate Selection (Ctrl+D)");
        miFlip.Header = Pick("水平翻转图标方向", "Flip Symbol Horizontally");
        miAlignH.Header = Pick("水平居中对齐所选", "Align Horizontal Center");
        miAlignV.Header = Pick("垂直居中对齐所选", "Align Vertical Center");
        miDistH.Header = Pick("水平等距分布所选", "Distribute Horizontally");
        miNewGrp.Header = Pick("新建功能分区框", "Add Subsystem Region");
        miFitGrp.Header = Pick("分区框自动贴合内部元件", "Fit Region to Contents");
        miDel.Header = Pick("删除所选 (Del)", "Delete Selection (Del)");
        miAuto.Header = Pick("一键整理全图布局", "Auto-Arrange Diagram");
        miSelAll.Header = Pick("全选元件 (Ctrl+A)", "Select All (Ctrl+A)");
    }

    private string GenerateId(string prefix)
    {
        int i = _doc.Nodes.Count + _doc.Wires.Count + _doc.Groups.Count + 1;
        while (_doc.Nodes.Any(n => n.Id == $"{prefix}{i}")
            || _doc.Wires.Any(w => w.Id == $"{prefix}{i}")
            || _doc.Groups.Any(g => g.Id == $"{prefix}{i}"))
            i++;
        return $"{prefix}{i}";
    }
}
