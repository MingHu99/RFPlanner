using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

public sealed partial class CustomDiagramCanvas
{
    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        var miDup = new MenuItem { Header = Pick("复制所选元件 (Ctrl+D)", "Duplicate Selection (Ctrl+D)") };
        miDup.Click += (_, _) => DuplicateSelection();
        var miFlip = new MenuItem { Header = Pick("水平翻转图标方向", "Flip Symbol Horizontally") };
        miFlip.Click += (_, _) =>
        {
            if (_selectedNodeIds.Count == 0) return;
            BeforeMutate?.Invoke();
            foreach (var n in _doc.Nodes.Where(n => _selectedNodeIds.Contains(n.Id)))
                n.FlipHorizontal = !n.FlipHorizontal;
            InvalidateVisual();
            DocumentMutated?.Invoke();
        };
        var miAlignH = new MenuItem { Header = Pick("水平居中对齐所选", "Align Horizontal Center") };
        miAlignH.Click += (_, _) =>
        {
            if (_selectedNodeIds.Count < 2) return;
            BeforeMutate?.Invoke();
            CustomDiagramEngine.AlignHorizontalCenter(_doc, _selectedNodeIds);
            CustomDiagramEngine.RefitAutoFitGroups(_doc);
            UpdateCanvasSize();
            InvalidateVisual();
            DocumentMutated?.Invoke();
        };
        var miAlignV = new MenuItem { Header = Pick("垂直居中对齐所选", "Align Vertical Center") };
        miAlignV.Click += (_, _) =>
        {
            if (_selectedNodeIds.Count < 2) return;
            BeforeMutate?.Invoke();
            CustomDiagramEngine.AlignVerticalCenter(_doc, _selectedNodeIds);
            CustomDiagramEngine.RefitAutoFitGroups(_doc);
            UpdateCanvasSize();
            InvalidateVisual();
            DocumentMutated?.Invoke();
        };
        var miDistH = new MenuItem { Header = Pick("水平等距分布所选", "Distribute Horizontally") };
        miDistH.Click += (_, _) =>
        {
            if (_selectedNodeIds.Count < 3) return;
            BeforeMutate?.Invoke();
            CustomDiagramEngine.DistributeHorizontally(_doc, _selectedNodeIds);
            CustomDiagramEngine.RefitAutoFitGroups(_doc);
            UpdateCanvasSize();
            InvalidateVisual();
            DocumentMutated?.Invoke();
        };
        var miNewGrp = new MenuItem { Header = Pick("新建功能分区框", "Add Subsystem Region") };
        miNewGrp.Click += (_, _) => AddGroupBox();
        var miFitGrp = new MenuItem { Header = Pick("分区框自动贴合内部元件", "Fit Region to Contents") };
        miFitGrp.Click += (_, _) =>
        {
            if (_selectedGroupId != null && _doc.Groups.FirstOrDefault(g => g.Id == _selectedGroupId) is DiagramGroupBox gb)
            {
                var probeDoc = _doc.Clone();
                var probeBox = probeDoc.Groups.FirstOrDefault(g => g.Id == gb.Id);
                bool fitOk = probeBox != null && CustomDiagramEngine.FitGroupBoxToContents(probeDoc, probeBox);
                bool moved = fitOk && (Math.Abs(probeBox!.X - gb.X) > 0.1 || Math.Abs(probeBox.Y - gb.Y) > 0.1
                    || Math.Abs(probeBox.Width - gb.Width) > 0.1 || Math.Abs(probeBox.Height - gb.Height) > 0.1);
                bool groupChanged = fitOk && probeDoc.Nodes.Count == _doc.Nodes.Count
                    && probeDoc.Nodes.Where((pn, i) => !string.Equals(pn.Group, _doc.Nodes[i].Group, StringComparison.Ordinal)).Any();
                if (moved || groupChanged)
                {
                    BeforeMutate?.Invoke();
                    CustomDiagramEngine.FitGroupBoxToContents(_doc, gb);
                    UpdateCanvasSize();
                    InvalidateVisual();
                    DocumentMutated?.Invoke();
                }
            }
        };
        var miDel = new MenuItem { Header = Pick("删除所选 (Del)", "Delete Selection (Del)") };
        miDel.Click += (_, _) => DeleteSelection();
        var miAuto = new MenuItem { Header = Pick("一键整理全图布局", "Auto-Arrange Diagram") };
        miAuto.Click += (_, _) => AutoArrangeRequested?.Invoke();
        var miSelAll = new MenuItem { Header = Pick("全选元件 (Ctrl+A)", "Select All (Ctrl+A)") };
        miSelAll.Click += (_, _) => SelectAllNodes();

        menu.Items.Add(miDup);
        menu.Items.Add(miFlip);
        menu.Items.Add(new Separator());
        menu.Items.Add(miAlignH);
        menu.Items.Add(miAlignV);
        menu.Items.Add(miDistH);
        menu.Items.Add(new Separator());
        menu.Items.Add(miNewGrp);
        menu.Items.Add(miFitGrp);
        menu.Items.Add(new Separator());
        menu.Items.Add(miDel);
        menu.Items.Add(new Separator());
        menu.Items.Add(miAuto);
        menu.Items.Add(miSelAll);

        menu.Opened += (_, _) =>
        {
            RefreshContextMenuHeaders(miDup, miFlip, miAlignH, miAlignV, miDistH, miNewGrp, miFitGrp, miDel, miAuto, miSelAll);
            bool hasNode = _selectedNodeIds.Count > 0;
            bool hasGroup = _selectedGroupId != null;
            bool hasAny = hasNode || _selectedWireId != null || hasGroup;
            miDup.IsEnabled = hasNode || hasGroup;
            miFlip.IsEnabled = hasNode;
            miAlignH.IsEnabled = _selectedNodeIds.Count >= 2;
            miAlignV.IsEnabled = _selectedNodeIds.Count >= 2;
            miDistH.IsEnabled = _selectedNodeIds.Count >= 3;
            miFitGrp.IsEnabled = hasGroup;
            miDel.IsEnabled = hasAny;
            miAuto.IsEnabled = _doc.Nodes.Count > 0;
            miSelAll.IsEnabled = _doc.Nodes.Count > 0;
        };
        return menu;
    }

    private void OnCanvasDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragSymbolFormat) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnCanvasDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DragSymbolFormat) && e.Data.GetData(DragSymbolFormat) is DiagramSymbolKind sym)
        {
            Point pt = e.GetPosition(this);
            AddSymbolNode(sym, pt.X, pt.Y);
            Focus();
            e.Handled = true;
        }
    }

    private (DiagramNode Node, DiagramPortSide Side)? HitTestPort(Point pt, double radius = 9.0)
    {
        // Check hovered or selected nodes first, then all nodes if ConnectToolActive
        for (int i = _doc.Nodes.Count - 1; i >= 0; i--)
        {
            var n = _doc.Nodes[i];
            if (!ConnectToolActive && n.Id != _hoveredNodeId && !_selectedNodeIds.Contains(n.Id))
                continue;
            foreach (DiagramPortSide side in new[] { DiagramPortSide.Right, DiagramPortSide.Left, DiagramPortSide.Top, DiagramPortSide.Bottom })
            {
                var p = CustomDiagramEngine.GetPortPoint(n, side);
                if (double.Hypot(pt.X - p.X, pt.Y - p.Y) <= radius)
                    return (n, side);
            }
        }
        return null;
    }

    private DiagramNode? HitTestNode(Point pt)
    {
        for (int i = _doc.Nodes.Count - 1; i >= 0; i--)
        {
            var n = _doc.Nodes[i];
            if (pt.X >= n.X && pt.X <= n.X + n.Width && pt.Y >= n.Y && pt.Y <= n.Y + n.Height)
                return n;
        }
        return null;
    }

    private readonly Dictionary<string, DiagramNode> _wireNodeLookup = new(StringComparer.Ordinal);

    private Dictionary<string, DiagramNode> GetNodeLookup()
    {
        _wireNodeLookup.Clear();
        foreach (var n in _doc.Nodes)
        {
            if (n != null && !string.IsNullOrEmpty(n.Id))
                _wireNodeLookup.TryAdd(n.Id, n);
        }
        return _wireNodeLookup;
    }

    private DiagramWire? HitTestWire(Point pt, double tol = 7.0)
    {
        if (_doc.Wires.Count == 0) return null;
        var byId = GetNodeLookup();
        for (int i = _doc.Wires.Count - 1; i >= 0; i--)
        {
            var w = _doc.Wires[i];
            if (!byId.TryGetValue(w.FromNodeId, out var fn) || !byId.TryGetValue(w.ToNodeId, out var tn))
                continue;
            var pts = CustomDiagramEngine.ComputeWirePolyline(fn, w.FromPort, tn, w.ToPort, w.Orthogonal);
            for (int k = 1; k < pts.Count; k++)
            {
                if (PointToSegmentDist(pt, new Point(pts[k - 1].X, pts[k - 1].Y), new Point(pts[k].X, pts[k].Y)) <= tol)
                    return w;
            }
        }
        return null;
    }

    private static double PointToSegmentDist(Point p, Point a, Point b)
    {
        Vector ab = b - a;
        double lenSq = ab.LengthSquared;
        if (lenSq < 1e-6) return (p - a).Length;
        double t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lenSq, 0.0, 1.0);
        Point proj = new(a.X + t * ab.X, a.Y + t * ab.Y);
        return (p - proj).Length;
    }

    private static DiagramPortSide NearestPort(DiagramNode n, Point pt)
    {
        DiagramPortSide best = DiagramPortSide.Left;
        double bestD = double.PositiveInfinity;
        foreach (DiagramPortSide side in new[] { DiagramPortSide.Left, DiagramPortSide.Right, DiagramPortSide.Top, DiagramPortSide.Bottom })
        {
            var p = CustomDiagramEngine.GetPortPoint(n, side);
            double d = double.Hypot(pt.X - p.X, pt.Y - p.Y);
            if (d < bestD) { bestD = d; best = side; }
        }
        return best;
    }

    private static (GroupResizeHandle Handle, Point Pt)[] GetGroupResizeHandles(DiagramGroupBox g) =>
    [
        (GroupResizeHandle.NW, new Point(g.X, g.Y)),
        (GroupResizeHandle.N, new Point(g.X + g.Width * 0.5, g.Y)),
        (GroupResizeHandle.NE, new Point(g.X + g.Width, g.Y)),
        (GroupResizeHandle.E, new Point(g.X + g.Width, g.Y + g.Height * 0.5)),
        (GroupResizeHandle.SE, new Point(g.X + g.Width, g.Y + g.Height)),
        (GroupResizeHandle.S, new Point(g.X + g.Width * 0.5, g.Y + g.Height)),
        (GroupResizeHandle.SW, new Point(g.X, g.Y + g.Height)),
        (GroupResizeHandle.W, new Point(g.X, g.Y + g.Height * 0.5))
    ];

    private static Cursor CursorForHandle(GroupResizeHandle h) => h switch
    {
        GroupResizeHandle.NW or GroupResizeHandle.SE => Cursors.SizeNWSE,
        GroupResizeHandle.NE or GroupResizeHandle.SW => Cursors.SizeNESW,
        GroupResizeHandle.N or GroupResizeHandle.S => Cursors.SizeNS,
        GroupResizeHandle.E or GroupResizeHandle.W => Cursors.SizeWE,
        _ => Cursors.Arrow
    };

    private (DiagramGroupBox Box, GroupResizeHandle Handle)? HitTestSelectedGroupHandle(Point pt)
    {
        if (!_doc.ShowGroups || _selectedGroupId == null) return null;
        var g = _doc.Groups.FirstOrDefault(x => x.Id == _selectedGroupId);
        if (g == null) return null;
        foreach (var (h, hp) in GetGroupResizeHandles(g))
        {
            if (Math.Abs(pt.X - hp.X) <= 7.5 && Math.Abs(pt.Y - hp.Y) <= 7.5)
                return (g, h);
        }
        return null;
    }

    private DiagramGroupBox? HitTestGroupFrame(Point pt)
    {
        if (!_doc.ShowGroups || _doc.Groups.Count == 0) return null;
        for (int i = _doc.Groups.Count - 1; i >= 0; i--)
        {
            var g = _doc.Groups[i];
            if (pt.X < g.X - 6 || pt.X > g.X + g.Width + 6 || pt.Y < g.Y - 6 || pt.Y > g.Y + g.Height + 6)
                continue;
            bool inHeader = pt.X >= g.X && pt.X <= g.X + g.Width && pt.Y >= g.Y && pt.Y <= g.Y + 28.0;
            bool onBorder = Math.Abs(pt.X - g.X) <= 7.0
                         || Math.Abs(pt.X - (g.X + g.Width)) <= 7.0
                         || Math.Abs(pt.Y - g.Y) <= 7.0
                         || Math.Abs(pt.Y - (g.Y + g.Height)) <= 7.0;
            if (inHeader || onBorder)
                return g;
        }
        return null;
    }
}
