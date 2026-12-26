using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RFPlanner.Core.Engines;
using RFPlanner.Core.Export;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Controls;

public sealed partial class CustomDiagramCanvas
{
    private void OnCanvasRightMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (HasActiveTransientOp) { e.Handled = true; return; }
        Focus();
        Point pt = e.GetPosition(this);
        var hitNode = HitTestNode(pt);
        if (hitNode != null)
        {
            if (!_selectedNodeIds.Contains(hitNode.Id))
            {
                _selectedNodeIds.Clear();
                _selectedNodeIds.Add(hitNode.Id);
                if (_selectedNodeIds.Count > 0)
                    _selectedGroupId = null;
                _selectedWireId = null;
                _selectedGroupId = null;
                InvalidateVisual();
                SelectionChanged?.Invoke();
            }
            return;
        }
        var hitWire = HitTestWire(pt);
        if (hitWire != null)
        {
            if (_selectedWireId != hitWire.Id)
            {
                _selectedNodeIds.Clear();
                _selectedWireId = hitWire.Id;
                _selectedGroupId = null;
                InvalidateVisual();
                SelectionChanged?.Invoke();
            }
            return;
        }
        var hitGrp = HitTestGroupFrame(pt);
        if (hitGrp != null && _selectedGroupId != hitGrp.Id)
        {
            _selectedNodeIds.Clear();
            _selectedWireId = null;
            _selectedGroupId = hitGrp.Id;
            InvalidateVisual();
            SelectionChanged?.Invoke();
        }
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        Point pt = e.GetPosition(this);

        // 0. Selected group box resize handles
        if (HitTestSelectedGroupHandle(pt) is { } hHit)
        {
            _activeGroupId = hHit.Box.Id;
            _activeResizeHandle = hHit.Handle;
            _groupDragMoved = false;
            _dragStartMouse = pt;
            _groupStartRect = (hHit.Box.X, hHit.Box.Y, hHit.Box.Width, hHit.Box.Height);
            _groupStartAutoFit = hHit.Box.AutoFit;
            CaptureMouse();
            Cursor = CursorForHandle(hHit.Handle);
            e.Handled = true;
            return;
        }

        // 1. Direct port-to-port wire creation (skip on double-click so compact Note/RfPort always open rename)
        if (e.ClickCount < 2 && HitTestPort(pt) is { } portHit)
        {
            BeginWireDrag(portHit.Node.Id, portHit.Side, pt);
            e.Handled = true;
            return;
        }

        // 2. Node hit
        var hitNode = HitTestNode(pt);
        if (hitNode != null)
        {
            if (ConnectToolActive)
            {
                BeginWireDrag(hitNode.Id, NearestPort(hitNode, pt), pt);
                e.Handled = true;
                return;
            }

            if (e.ClickCount == 2)
            {
                _selectedNodeIds.Clear();
                _selectedNodeIds.Add(hitNode.Id);
                _selectedWireId = null;
                _selectedGroupId = null;
                InvalidateVisual();
                SelectionChanged?.Invoke();
                NodeDoubleClicked?.Invoke(hitNode.Id);
                e.Handled = true;
                return;
            }

            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            _pendingIsolateNodeId = null;
            if (shift)
            {
                if (!_selectedNodeIds.Add(hitNode.Id))
                    _selectedNodeIds.Remove(hitNode.Id);
                _selectedWireId = null;
                _selectedGroupId = null;
            }
            else if (!_selectedNodeIds.Contains(hitNode.Id))
            {
                _selectedNodeIds.Clear();
                _selectedNodeIds.Add(hitNode.Id);
                _selectedWireId = null;
                _selectedGroupId = null;
            }
            else if (_selectedNodeIds.Count > 1)
            {
                _pendingIsolateNodeId = hitNode.Id;
            }

            _isDraggingNodes = _selectedNodeIds.Count > 0;
            _dragMoved = false;
            _dragStartMouse = pt;
            _dragStartPos = new Dictionary<string, (double X, double Y, string Group)>(StringComparer.Ordinal);
            foreach (var n in _doc.Nodes)
            {
                if (_selectedNodeIds.Contains(n.Id))
                    _dragStartPos[n.Id] = (n.X, n.Y, n.Group);
            }
            if (_isDraggingNodes) CaptureMouse();
            InvalidateVisual();
            SelectionChanged?.Invoke();
            e.Handled = true;
            return;
        }

        // 3. Wire hit
        var hitWire = HitTestWire(pt);
        if (hitWire != null)
        {
            _selectedNodeIds.Clear();
            _selectedWireId = hitWire.Id;
            _selectedGroupId = null;
            InvalidateVisual();
            SelectionChanged?.Invoke();
            e.Handled = true;
            return;
        }

        // 4. Group box header or perimeter hit -> select, rename, or move whole subsystem!
        var hitGrp = HitTestGroupFrame(pt);
        if (hitGrp != null)
        {
            _selectedNodeIds.Clear();
            _selectedWireId = null;
            _selectedGroupId = hitGrp.Id;
            InvalidateVisual();
            SelectionChanged?.Invoke();

            if (e.ClickCount == 2)
            {
                GroupDoubleClicked?.Invoke(hitGrp.Id);
                e.Handled = true;
                return;
            }

            _isDraggingGroup = true;
            _groupDragMoved = false;
            _activeGroupId = hitGrp.Id;
            _dragStartMouse = pt;
            _groupStartRect = (hitGrp.X, hitGrp.Y, hitGrp.Width, hitGrp.Height);
            _groupStartAutoFit = hitGrp.AutoFit;
            _groupDragDetached = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            _groupMemberStartPos.Clear();
            if (!_groupDragDetached)
            {
                foreach (var n in _doc.Nodes)
                {
                    double cx = n.X + n.Width * 0.5, cy = n.Y + n.Height * 0.5;
                    if (cx >= hitGrp.X && cx <= hitGrp.X + hitGrp.Width && cy >= hitGrp.Y && cy <= hitGrp.Y + hitGrp.Height)
                        _groupMemberStartPos[n.Id] = (n.X, n.Y);
                }
            }
            CaptureMouse();
            e.Handled = true;
            return;
        }

        // 5. Empty space: clear selection & start rubber-band marquee
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            _selectedNodeIds.Clear();
            _selectedWireId = null;
            _selectedGroupId = null;
            SelectionChanged?.Invoke();
        }
        _isMarquee = true;
        _marqueeStart = pt;
        _marqueeCurrent = pt;
        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    private void BeginWireDrag(string fromId, DiagramPortSide fromPort, Point pt)
    {
        _isWiring = true;
        _wireFromId = fromId;
        _wireFromPort = fromPort;
        _wireCurrentPt = pt;
        _wireSnapTargetId = null;
        CaptureMouse();
        Cursor = Cursors.Cross;
        InvalidateVisual();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        Point pt = e.GetPosition(this);

        if (_activeResizeHandle != GroupResizeHandle.None && _activeGroupId != null)
        {
            var g = _doc.Groups.FirstOrDefault(x => x.Id == _activeGroupId);
            if (g == null) { CancelTransientOps(); return; }
            double dx = pt.X - _dragStartMouse.X;
            double dy = pt.Y - _dragStartMouse.Y;
            if (!_groupDragMoved && Math.Abs(dx) < 2.0 && Math.Abs(dy) < 2.0) return;
            if (!_groupDragMoved)
            {
                BeforeMutate?.Invoke();
                _groupDragMoved = true;
            }

            double minW = 120.0, minH = 90.0;
            double x = _groupStartRect.X, y = _groupStartRect.Y, w = _groupStartRect.W, h = _groupStartRect.H;
            double right = x + w, bottom = y + h;
            double SnapEdge(double val) => _doc.SnapToGrid ? CustomDiagramEngine.Snap(val, 10.0) : Math.Round(val);

            if (_activeResizeHandle is GroupResizeHandle.E or GroupResizeHandle.NE or GroupResizeHandle.SE)
                w = Math.Max(minW, SnapEdge(right + dx) - x);
            if (_activeResizeHandle is GroupResizeHandle.S or GroupResizeHandle.SE or GroupResizeHandle.SW)
                h = Math.Max(minH, SnapEdge(bottom + dy) - y);
            if (_activeResizeHandle is GroupResizeHandle.W or GroupResizeHandle.NW or GroupResizeHandle.SW)
            {
                double maxNewX = Math.Max(20.0, right - minW);
                double newX = Math.Clamp(SnapEdge(x + dx), 20.0, maxNewX);
                w = Math.Max(minW, right - newX);
                x = newX;
            }
            if (_activeResizeHandle is GroupResizeHandle.N or GroupResizeHandle.NW or GroupResizeHandle.NE)
            {
                double maxNewY = Math.Max(76.0, bottom - minH);
                double newY = Math.Clamp(SnapEdge(y + dy), 76.0, maxNewY);
                h = Math.Max(minH, bottom - newY);
                y = newY;
            }

            g.X = x; g.Y = y; g.Width = w; g.Height = h;
            g.AutoFit = false;
            UpdateCanvasSize();
            InvalidateVisual();
            return;
        }

        if (_isDraggingGroup && _activeGroupId != null)
        {
            var g = _doc.Groups.FirstOrDefault(x => x.Id == _activeGroupId);
            if (g == null) { CancelTransientOps(); return; }
            double dx = pt.X - _dragStartMouse.X;
            double dy = pt.Y - _dragStartMouse.Y;
            if (!_groupDragMoved && Math.Abs(dx) < 3.0 && Math.Abs(dy) < 3.0) return;
            if (!_groupDragMoved)
            {
                BeforeMutate?.Invoke();
                _groupDragMoved = true;
                Cursor = Cursors.SizeAll;
            }

            double newX = Math.Max(20.0, _doc.SnapToGrid ? CustomDiagramEngine.Snap(_groupStartRect.X + dx) : Math.Round(_groupStartRect.X + dx));
            double newY = Math.Max(76.0, _doc.SnapToGrid ? CustomDiagramEngine.Snap(_groupStartRect.Y + dy) : Math.Round(_groupStartRect.Y + dy));
            double effDx = newX - _groupStartRect.X;
            double effDy = newY - _groupStartRect.Y;
            g.X = newX;
            g.Y = newY;
            if (_groupDragDetached) g.AutoFit = false;

            foreach (var n in _doc.Nodes)
            {
                if (_groupMemberStartPos.TryGetValue(n.Id, out var start))
                {
                    n.X = Math.Max(20.0, start.X + effDx);
                    n.Y = Math.Max(80.0, start.Y + effDy);
                }
            }

            UpdateCanvasSize();
            InvalidateVisual();
            return;
        }

        if (_isWiring)
        {
            _wireCurrentPt = pt;
            _wireSnapTargetId = null;
            var targetNode = HitTestNode(pt);
            if (targetNode != null && targetNode.Id != _wireFromId)
            {
                _wireSnapTargetId = targetNode.Id;
                _wireSnapTargetPort = NearestPort(targetNode, pt);
            }
            else
            {
                // Also snap to nearby port within 14px
                foreach (var n in _doc.Nodes)
                {
                    if (n.Id == _wireFromId) continue;
                    foreach (DiagramPortSide side in new[] { DiagramPortSide.Left, DiagramPortSide.Right, DiagramPortSide.Top, DiagramPortSide.Bottom })
                    {
                        var p = CustomDiagramEngine.GetPortPoint(n, side);
                        if (double.Hypot(pt.X - p.X, pt.Y - p.Y) <= 14.0)
                        {
                            _wireSnapTargetId = n.Id;
                            _wireSnapTargetPort = side;
                            break;
                        }
                    }
                    if (_wireSnapTargetId != null) break;
                }
            }
            InvalidateVisual();
            return;
        }

        if (_isDraggingNodes)
        {
            double dx = pt.X - _dragStartMouse.X;
            double dy = pt.Y - _dragStartMouse.Y;
            if (!_dragMoved && Math.Abs(dx) < 3.0 && Math.Abs(dy) < 3.0) return;

            if (!_dragMoved)
            {
                BeforeMutate?.Invoke();
                _dragMoved = true;
                Cursor = Cursors.SizeAll;
            }

            _guideX = null;
            _guideY = null;

            bool altDetach = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            double minFloorY = 80.0;
            double minStartX = double.PositiveInfinity, minStartY = double.PositiveInfinity;
            var draggedNodes = new List<DiagramNode>();
            foreach (var n in _doc.Nodes)
            {
                if (!_dragStartPos.TryGetValue(n.Id, out var start)) continue;
                draggedNodes.Add(n);
                if (start.X < minStartX) minStartX = start.X;
                if (start.Y < minStartY) minStartY = start.Y;
                if (!altDetach && !string.IsNullOrWhiteSpace(start.Group)
                    && _doc.Groups.Any(g => g.AutoFit && string.Equals(g.Title?.Trim(), start.Group.Trim(), StringComparison.OrdinalIgnoreCase)))
                    minFloorY = 108.0;
            }

            if (draggedNodes.Count > 1)
            {
                double effDx = _doc.SnapToGrid ? CustomDiagramEngine.Snap(dx) : Math.Round(dx);
                double effDy = _doc.SnapToGrid ? CustomDiagramEngine.Snap(dy) : Math.Round(dy);
                effDx = effDx < 0 ? Math.Max(effDx, 20.0 - minStartX) : effDx;
                effDy = effDy < 0 ? Math.Max(effDy, minFloorY - minStartY) : effDy;
                foreach (var n in draggedNodes)
                {
                    var start = _dragStartPos[n.Id];
                    n.X = Math.Round(start.X + effDx);
                    n.Y = Math.Round(start.Y + effDy);
                }
            }
            else
            {
                foreach (var n in draggedNodes)
                {
                    var start = _dragStartPos[n.Id];
                    double rawCx = start.X + n.Width * 0.5 + dx;
                    double rawCy = start.Y + n.Height * 0.5 + dy;
                    if (_doc.SnapToGrid)
                    {
                        rawCx = CustomDiagramEngine.Snap(rawCx);
                        rawCy = CustomDiagramEngine.Snap(rawCy);
                    }
                    n.X = Math.Max(20.0, Math.Round(rawCx - n.Width * 0.5));
                    n.Y = Math.Max(minFloorY, Math.Round(rawCy - n.Height * 0.5));
                }
            }

            // Smart alignment guides for single-node drag
            if (_selectedNodeIds.Count == 1 && _doc.Nodes.FirstOrDefault(n => _selectedNodeIds.Contains(n.Id)) is DiagramNode dragged)
            {
                double dcx = dragged.X + dragged.Width * 0.5;
                double dcy = dragged.Y + dragged.Height * 0.5;
                foreach (var other in _doc.Nodes)
                {
                    if (other.Id == dragged.Id) continue;
                    double ocx = other.X + other.Width * 0.5;
                    double ocy = other.Y + other.Height * 0.5;
                    if (_guideX == null && Math.Abs(dcx - ocx) <= 6.0)
                    {
                        dragged.X = Math.Max(20.0, ocx - dragged.Width * 0.5);
                        _guideX = ocx;
                    }
                    if (_guideY == null && Math.Abs(dcy - ocy) <= 6.0)
                    {
                        dragged.Y = Math.Max(minFloorY, ocy - dragged.Height * 0.5);
                        _guideY = ocy;
                    }
                }
            }

            // Live AutoFit: expand/shrink partition boxes smoothly as inner devices move (hold Alt to detach from group)
            if (altDetach)
            {
                foreach (var n in draggedNodes)
                    n.Group = "";
            }
            CustomDiagramEngine.RefitAutoFitGroups(_doc);

            UpdateCanvasSize();
            InvalidateVisual();
            return;
        }

        if (_isMarquee)
        {
            _marqueeCurrent = pt;
            InvalidateVisual();
            return;
        }

        // Hover feedback (including selected group resize handles & group borders)
        var handleHit = HitTestSelectedGroupHandle(pt);
        if (handleHit is { } hh)
        {
            Cursor = CursorForHandle(hh.Handle);
            if (_hoveredNodeId != null || _hoveredPort != null || _hoveredWireId != null || _hoveredGroupId != hh.Box.Id)
            {
                _hoveredNodeId = null;
                _hoveredPort = null;
                _hoveredWireId = null;
                _hoveredGroupId = hh.Box.Id;
                InvalidateVisual();
            }
            return;
        }

        var pHit = HitTestPort(pt);
        var nHit = pHit?.Node ?? HitTestNode(pt);
        string? nextNode = nHit?.Id;
        DiagramPortSide? nextPort = pHit?.Side;
        string? nextWire = nHit == null ? HitTestWire(pt)?.Id : null;
        string? nextGrp = (nHit == null && nextWire == null) ? HitTestGroupFrame(pt)?.Id : null;

        if (nextNode != _hoveredNodeId || nextPort != _hoveredPort || nextWire != _hoveredWireId || nextGrp != _hoveredGroupId)
        {
            _hoveredNodeId = nextNode;
            _hoveredPort = nextPort;
            _hoveredWireId = nextWire;
            _hoveredGroupId = nextGrp;
            Cursor = nextPort != null || ConnectToolActive ? Cursors.Cross
                : nextNode != null ? Cursors.SizeAll
                : nextWire != null ? Cursors.Hand
                : nextGrp != null ? Cursors.SizeAll
                : Cursors.Arrow;
            InvalidateVisual();
        }
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_activeResizeHandle != GroupResizeHandle.None || _isDraggingGroup)
        {
            bool moved = _groupDragMoved;
            if (moved)
            {
                foreach (var n in _doc.Nodes) SyncNodeGroupMembership(n);
                CustomDiagramEngine.RefitAutoFitGroups(_doc);
            }
            CancelTransientOps();
            if (moved) DocumentMutated?.Invoke();
            e.Handled = true;
            return;
        }

        if (_isWiring)
        {
            if (_wireFromId != null && _wireSnapTargetId != null && _wireFromId != _wireSnapTargetId)
            {
                BeforeMutate?.Invoke();
                var fromNode = _doc.Nodes.FirstOrDefault(n => n.Id == _wireFromId);
                bool isLo = fromNode?.Symbol is DiagramSymbolKind.LoSource or DiagramSymbolKind.CrystalRef or DiagramSymbolKind.PllSynth;
                bool isPwr = fromNode?.Symbol is DiagramSymbolKind.PowerDist or DiagramSymbolKind.DcDcConv or DiagramSymbolKind.LdoReg;
                bool isCtrl = fromNode?.Symbol is DiagramSymbolKind.McuCtrl or DiagramSymbolKind.FpgaCtrl or DiagramSymbolKind.CommBus or DiagramSymbolKind.PowerMonitor;
                var wireKind = isPwr ? DiagramWireKind.PowerRail
                    : isCtrl ? DiagramWireKind.Control
                    : isLo ? DiagramWireKind.LoFeed
                    : DiagramWireKind.RfSignal;
                var wire = new DiagramWire
                {
                    Id = GenerateId("w"),
                    FromNodeId = _wireFromId,
                    FromPort = _wireFromPort,
                    ToNodeId = _wireSnapTargetId,
                    ToPort = _wireSnapTargetPort,
                    Kind = wireKind,
                    Label = isLo && !string.IsNullOrWhiteSpace(fromNode?.Subtitle) ? $"LO {fromNode!.Subtitle}" : "",
                    Orthogonal = true
                };
                _doc.Wires.Add(wire);
                _selectedNodeIds.Clear();
                _selectedGroupId = null;
                _selectedWireId = wire.Id;
                SelectionChanged?.Invoke();
                DocumentMutated?.Invoke();
            }
            CancelTransientOps();
            e.Handled = true;
            return;
        }

        if (_isDraggingNodes)
        {
            bool moved = _dragMoved;
            string? isolateId = !moved ? _pendingIsolateNodeId : null;
            if (moved)
            {
                bool altDetach = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
                foreach (var n in _doc.Nodes.Where(x => _selectedNodeIds.Contains(x.Id)))
                    SyncNodeGroupMembership(n, allowAutoFitDetach: altDetach);
                CustomDiagramEngine.RefitAutoFitGroups(_doc);
            }
            else if (isolateId != null)
            {
                _selectedNodeIds.Clear();
                _selectedNodeIds.Add(isolateId);
                _selectedWireId = null;
                _selectedGroupId = null;
            }
            CancelTransientOps();
            if (isolateId != null) SelectionChanged?.Invoke();
            if (moved) DocumentMutated?.Invoke();
            e.Handled = true;
            return;
        }

        if (_isMarquee)
        {
            var rect = new Rect(_marqueeStart, _marqueeCurrent);
            if (rect.Width > 5 && rect.Height > 5)
            {
                foreach (var n in _doc.Nodes)
                {
                    if (rect.IntersectsWith(new Rect(n.X, n.Y, n.Width, n.Height)))
                        _selectedNodeIds.Add(n.Id);
                }
                if (_selectedNodeIds.Count > 0)
                    _selectedGroupId = null;
                _selectedWireId = null;
                SelectionChanged?.Invoke();
            }
            CancelTransientOps();
            e.Handled = true;
        }
    }

    private void CancelTransientOps(bool revertInProgress = false)
    {
        bool reverted = false;
        if (revertInProgress)
        {
            if (_isDraggingNodes && _dragMoved)
            {
                foreach (var n in _doc.Nodes)
                {
                    if (_dragStartPos.TryGetValue(n.Id, out var start))
                    {
                        n.X = start.X;
                        n.Y = start.Y;
                        n.Group = start.Group;
                    }
                }
                CustomDiagramEngine.RefitAutoFitGroups(_doc);
                UpdateCanvasSize();
                reverted = true;
            }
            else if ((_isDraggingGroup || _activeResizeHandle != GroupResizeHandle.None) && _groupDragMoved && _activeGroupId != null)
            {
                var g = _doc.Groups.FirstOrDefault(x => x.Id == _activeGroupId);
                if (g != null)
                {
                    g.X = _groupStartRect.X;
                    g.Y = _groupStartRect.Y;
                    g.Width = _groupStartRect.W;
                    g.Height = _groupStartRect.H;
                    g.AutoFit = _groupStartAutoFit;
                }
                foreach (var n in _doc.Nodes)
                {
                    if (_groupMemberStartPos.TryGetValue(n.Id, out var start))
                    {
                        n.X = start.X;
                        n.Y = start.Y;
                    }
                }
                UpdateCanvasSize();
                reverted = true;
            }
        }

        _isDraggingNodes = false;
        _dragMoved = false;
        _pendingIsolateNodeId = null;
        _isDraggingGroup = false;
        _groupDragMoved = false;
        _groupDragDetached = false;
        _activeResizeHandle = GroupResizeHandle.None;
        _activeGroupId = null;
        _groupMemberStartPos.Clear();
        _isMarquee = false;
        _isWiring = false;
        _wireFromId = null;
        _wireSnapTargetId = null;
        _guideX = null;
        _guideY = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Cursor = ConnectToolActive ? Cursors.Cross : Cursors.Arrow;
        if (reverted) CancelMutate?.Invoke();
        InvalidateVisual();
    }

    private void OnCanvasKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (key == Key.Escape)
        {
            if (HasActiveTransientOp)
                CancelTransientOps(revertInProgress: true);
            else
                ClearSelection();
            e.Handled = true;
            return;
        }
        if (HasActiveTransientOp)
        {
            e.Handled = true;
            return;
        }
        if (key is Key.Delete or Key.Back)
        {
            DeleteSelection();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && key == Key.A)
        {
            SelectAllNodes();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && key == Key.D)
        {
            DuplicateSelection();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && key == Key.Z)
        {
            UndoRequested?.Invoke();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && key == Key.Y)
        {
            RedoRequested?.Invoke();
            e.Handled = true;
        }
        else if (_selectedNodeIds.Count > 0 && key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            double step = (mods & ModifierKeys.Shift) != 0 ? 5.0 : CustomDiagramEngine.GridStep;
            double dx = key == Key.Left ? -step : key == Key.Right ? step : 0;
            double dy = key == Key.Up ? -step : key == Key.Down ? step : 0;
            bool altDetach = (mods & ModifierKeys.Alt) != 0;
            var nudgeNodes = _doc.Nodes.Where(n => _selectedNodeIds.Contains(n.Id)).ToList();
            if (nudgeNodes.Count > 0)
            {
                double minX = nudgeNodes.Min(n => n.X), minY = nudgeNodes.Min(n => n.Y);
                double minFloorY = (!altDetach && nudgeNodes.Any(n => !string.IsNullOrWhiteSpace(n.Group)
                    && _doc.Groups.Any(g => g.AutoFit && string.Equals(g.Title?.Trim(), n.Group.Trim(), StringComparison.OrdinalIgnoreCase)))) ? 108.0 : 80.0;
                double effDx = dx < 0 ? Math.Max(dx, 20.0 - minX) : dx;
                double effDy = dy < 0 ? Math.Max(dy, minFloorY - minY) : dy;
                if (Math.Abs(effDx) < 1e-6 && Math.Abs(effDy) < 1e-6) { e.Handled = true; return; }
                string nudgeKey = $"nudge:{string.Join(",", _selectedNodeIds.OrderBy(x => x))}";
                if (BeforeCoalescedMutate != null) BeforeCoalescedMutate.Invoke(nudgeKey); else BeforeMutate?.Invoke();
                foreach (var n in nudgeNodes)
                {
                    n.X = Math.Round(n.X + effDx);
                    n.Y = Math.Round(n.Y + effDy);
                    SyncNodeGroupMembership(n, allowAutoFitDetach: altDetach);
                }
            }
            CustomDiagramEngine.RefitAutoFitGroups(_doc);
            UpdateCanvasSize();
            InvalidateVisual();
            DocumentMutated?.Invoke();
            e.Handled = true;
        }
    }
}
