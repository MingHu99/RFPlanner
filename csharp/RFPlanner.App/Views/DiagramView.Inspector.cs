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
using RFPlanner.Core.Models;
using RFPlanner.Core.Storage;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class DiagramView
{
    private string? _renamingGroupBoxId;
    private HashSet<string>? _renamingGroupMemberIds;
    private bool _nodeGroupDirty;

    private void ResetGroupRenameSession()
    {
        _renamingGroupBoxId = null;
        _renamingGroupMemberIds = null;
    }

    private void SyncInspector()
    {
        if (_app.DiagramMode != DiagramViewMode.CustomEditor) return;
        SyncToolAndUndoButtons();

        var doc = CustomCanvas.Document;
        var selNodes = CustomCanvas.SelectedNodeIds;
        var selWireId = CustomCanvas.SelectedWireId;
        var selGroupId = CustomCanvas.SelectedGroupId;
        if (!string.Equals(selGroupId, _renamingGroupBoxId, StringComparison.Ordinal))
            ResetGroupRenameSession();

        _syncingInspector = true;
        if (!NodeGroupBox.IsKeyboardFocused)
            _nodeGroupDirty = false;
        CanvasInspectorPanel.Visibility = Visibility.Collapsed;
        NodeInspectorPanel.Visibility = Visibility.Collapsed;
        MultiInspectorPanel.Visibility = Visibility.Collapsed;
        WireInspectorPanel.Visibility = Visibility.Collapsed;
        GroupInspectorPanel.Visibility = Visibility.Collapsed;

        if (selGroupId != null && doc.Groups.FirstOrDefault(g => g.Id == selGroupId) is DiagramGroupBox grpBox)
        {
            GroupInspectorPanel.Visibility = Visibility.Visible;
            if (!GroupTitleBox.IsKeyboardFocused) GroupTitleBox.Text = grpBox.Title;
            if (!GroupWidthBox.IsKeyboardFocused) { GroupWidthBox.Text = grpBox.Width.ToString("0", CultureInfo.InvariantCulture); GroupWidthBox.Tag = null; }
            if (!GroupHeightBox.IsKeyboardFocused) { GroupHeightBox.Text = grpBox.Height.ToString("0", CultureInfo.InvariantCulture); GroupHeightBox.Tag = null; }
            int cIdx = Array.FindIndex(GroupColorKeys, k => string.Equals(k, grpBox.ColorKey, StringComparison.OrdinalIgnoreCase));
            if (cIdx < 0) cIdx = 0;
            if (GroupColorCombo.SelectedIndex != cIdx) GroupColorCombo.SelectedIndex = cIdx;
            GroupAutoFitCheck.IsChecked = grpBox.AutoFit;
        }
        else if (selNodes.Count == 1 && doc.Nodes.FirstOrDefault(n => n.Id == selNodes.First()) is DiagramNode node)
        {
            NodeInspectorPanel.Visibility = Visibility.Visible;
            int symIdx = -1;
            for (int i = 0; i < DiagramSymbolCatalog.All.Count; i++)
                if (DiagramSymbolCatalog.All[i].Kind == node.Symbol) { symIdx = i; break; }
            if (symIdx >= 0 && NodeSymbolCombo.SelectedIndex != symIdx) NodeSymbolCombo.SelectedIndex = symIdx;
            if (!NodeTitleBox.IsKeyboardFocused) NodeTitleBox.Text = node.Title;
            if (!NodeSubBox.IsKeyboardFocused) NodeSubBox.Text = node.Subtitle;
            if (!NodeParamBox.IsKeyboardFocused) NodeParamBox.Text = node.ParamText;
            if (!NodeGroupBox.IsKeyboardFocused) NodeGroupBox.Text = node.Group;
            if (!NodeWidthBox.IsKeyboardFocused) { NodeWidthBox.Text = node.Width.ToString("0", CultureInfo.InvariantCulture); NodeWidthBox.Tag = null; }
            if (!NodeHeightBox.IsKeyboardFocused) { NodeHeightBox.Text = node.Height.ToString("0", CultureInfo.InvariantCulture); NodeHeightBox.Tag = null; }
            NodeFlipCheck.IsChecked = node.FlipHorizontal;

            // Read-only live chain data readout for linked RF stages (M7 Pin 3)
            RefreshLinkedStageCard(node);
        }
        else if (selNodes.Count >= 2)
        {
            MultiInspectorPanel.Visibility = Visibility.Visible;
            MultiSelHeaderText.Text = Pick($"已选中 {selNodes.Count} 个元件", $"{selNodes.Count} Blocks Selected");
        }
        else if (selWireId != null && doc.Wires.FirstOrDefault(w => w.Id == selWireId) is DiagramWire wire)
        {
            WireInspectorPanel.Visibility = Visibility.Visible;
            if (!WireLabelBox.IsKeyboardFocused) WireLabelBox.Text = wire.Label;
            int kindIdx = (int)wire.Kind;
            if (WireKindCombo.SelectedIndex != kindIdx) WireKindCombo.SelectedIndex = kindIdx;
            WireOrthoCheck.IsChecked = wire.Orthogonal;
        }
        else
        {
            CanvasInspectorPanel.Visibility = Visibility.Visible;
            if (!DocTitleBox.IsKeyboardFocused) DocTitleBox.Text = doc.Title;
            if (!DocSubBox.IsKeyboardFocused) DocSubBox.Text = doc.Subtitle;
            ShowGridCheck.IsChecked = doc.ShowGrid;
            SnapGridCheck.IsChecked = doc.SnapToGrid;
            ShowGroupsCheck.IsChecked = doc.ShowGroups;
        }
        _syncingInspector = false;
    }

    private DiagramNode? GetSingleSelectedNode()
    {
        if (CustomCanvas.SelectedNodeIds.Count != 1) return null;
        string id = CustomCanvas.SelectedNodeIds.First();
        return CustomCanvas.Document.Nodes.FirstOrDefault(n => n.Id == id);
    }

    private DiagramWire? GetSelectedWire() =>
        CustomCanvas.SelectedWireId == null
            ? null
            : CustomCanvas.Document.Wires.FirstOrDefault(w => w.Id == CustomCanvas.SelectedWireId);

    private DiagramGroupBox? GetSelectedGroupBox() =>
        CustomCanvas.SelectedGroupId == null
            ? null
            : CustomCanvas.Document.Groups.FirstOrDefault(g => g.Id == CustomCanvas.SelectedGroupId);

    // ─── Right Inspector Event Handlers ─────────────────────────────────────────────────────
    private void DocMeta_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncingInspector) return;
        PushCoalescedTextUndo("doc_meta");
        var doc = CustomCanvas.Document;
        doc.Title = DocTitleBox.Text;
        doc.Subtitle = DocSubBox.Text;
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void DocFlags_Click(object sender, RoutedEventArgs e)
    {
        if (_syncingInspector) return;
        PushCustomUndo();
        var doc = CustomCanvas.Document;
        doc.ShowGrid = ShowGridCheck.IsChecked == true;
        doc.SnapToGrid = SnapGridCheck.IsChecked == true;
        doc.ShowGroups = ShowGroupsCheck.IsChecked == true;
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void RefreshLinkedStageCard(DiagramNode node)
    {
        var eval = _app.GetCachedEval();
        int linkedIdx = !string.IsNullOrEmpty(node.StageId)
            ? _app.Project.Stages.FindIndex(s => s.Id == node.StageId)
            : -1;
        if (linkedIdx >= 0 && linkedIdx < eval.Stages.Count)
        {
            var st = _app.Project.Stages[linkedIdx];
            var sr = eval.Stages[linkedIdx];
            var lines = new List<string>
            {
                Pick(
                    $"关联：S{sr.Index} · {st.Name} ({(string.IsNullOrWhiteSpace(st.PartNumber) ? "—" : st.PartNumber)})",
                    $"Linked: S{sr.Index} · {st.Name} ({(string.IsNullOrWhiteSpace(st.PartNumber) ? "—" : st.PartNumber)})"),
                $"Gain {sr.StageGainDb:+0.0;-0.0;0.0} dB · NF {sr.StageNfDb:F2} dB",
                $"Pin {sr.PinDbm:+0.0;-0.0;0.0} → Pout {sr.PoutDbm:+0.0;-0.0;0.0} dBm"
            };
            if (sr.EffectiveLoFreqMhz.HasValue)
                lines.Add($"LO {CascadeEngine.FormatFreq(sr.EffectiveLoFreqMhz.Value)} → Out {CascadeEngine.FormatFreq(sr.FreqOutMhz)}");
            LinkedStageSummaryText.Text = string.Join("\n", lines);
            string expectedTitle = $"S{sr.Index} {st.Name}";
            string expectedParam = sr.Bypassed
                ? "BYPASS"
                : FormattableString.Invariant($"G {sr.StageGainDb:+0.0;-0.0;0.0} / NF {sr.StageNfDb:F2}");
            bool inSync = node.Symbol == CustomDiagramEngine.MapStageToSymbol(sr)
                && string.Equals(node.Title ?? "", expectedTitle, StringComparison.Ordinal)
                && string.Equals(node.Subtitle ?? "", st.PartNumber ?? "", StringComparison.Ordinal)
                && string.Equals(node.ParamText ?? "", expectedParam, StringComparison.Ordinal);
            LinkedStageSyncBadge.Text = sr.Bypassed ? Pick("链路旁路", "Bypassed") : (inSync ? Pick("已同步 ✓", "Synced ✓") : Pick("待刷新", "Out of Sync"));
            LinkedStageSyncBadge.SetResourceReference(TextBlock.ForegroundProperty,
                sr.Bypassed ? "TextMutedBrush" : inSync ? "SuccessTextBrush" : "WarningTextBrush");
            LinkedStageCard.Visibility = Visibility.Visible;
        }
        else
        {
            LinkedStageCard.Visibility = Visibility.Collapsed;
        }
    }

    private void NodeSymbol_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingInspector) return;
        var node = GetSingleSelectedNode();
        int idx = NodeSymbolCombo.SelectedIndex;
        if (node == null || idx < 0 || idx >= DiagramSymbolCatalog.All.Count) return;
        var next = DiagramSymbolCatalog.All[idx].Kind;
        if (node.Symbol == next) return;
        PushCustomUndo();
        node.Symbol = next;
        double minH = MinNodeHeightForSymbol(next);
        if (node.Height < minH)
        {
            node.Height = minH;
            _syncingInspector = true;
            NodeHeightBox.Text = node.Height.ToString("0", CultureInfo.InvariantCulture);
            NodeHeightBox.Tag = null;
            _syncingInspector = false;
            CustomDiagramEngine.RefitAutoFitGroups(CustomCanvas.Document);
        }
        _app.MarkCustomDiagramDirty();
        CustomCanvas.RefreshVisual();
        RefreshLinkedStageCard(node);
    }

    private void NodeProp_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncingInspector) return;
        var node = GetSingleSelectedNode();
        if (node == null) return;
        PushCoalescedTextUndo($"node_prop:{node.Id}");
        node.Title = NodeTitleBox.Text;
        node.Subtitle = NodeSubBox.Text;
        node.ParamText = NodeParamBox.Text;
        if (!string.Equals(node.Group, NodeGroupBox.Text, StringComparison.Ordinal))
        {
            node.Group = NodeGroupBox.Text;
            _nodeGroupDirty = true;
        }
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
        RefreshLinkedStageCard(node);
    }

    internal static double MinNodeHeightForSymbol(DiagramSymbolKind sym) => sym switch
    {
        DiagramSymbolKind.Note or DiagramSymbolKind.SubBlock => 32.0,
        DiagramSymbolKind.RfPort => 52.0,
        _ => 64.0
    };

    private void NodeSize_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncingInspector) return;
        var node = GetSingleSelectedNode();
        if (node == null) return;
        double minH = MinNodeHeightForSymbol(node.Symbol);
        bool wValid = double.TryParse(NodeWidthBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && double.IsFinite(w) && w >= 48 && w <= 360;
        bool hValid = double.TryParse(NodeHeightBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double h) && double.IsFinite(h) && h >= minH && h <= 240;
        NodeWidthBox.Tag = wValid ? null : "Invalid";
        NodeHeightBox.Tag = hValid ? null : "Invalid";
        bool wChanged = wValid && Math.Abs(w - node.Width) > 0.5;
        bool hChanged = hValid && Math.Abs(h - node.Height) > 0.5;
        if (!wChanged && !hChanged) return;

        PushCoalescedTextUndo($"node_size:{node.Id}");
        if (wChanged) node.Width = w;
        if (hChanged) node.Height = h;
        CustomDiagramEngine.RefitAutoFitGroups(CustomCanvas.Document);
        CustomCanvas.RefreshVisual();
        _app.MarkCustomDiagramDirty(fullNotify: true);
    }

    private void NodeSize_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncingInspector) return;
        var node = GetSingleSelectedNode();
        if (node == null) return;
        if (NodeWidthBox.Tag != null || NodeHeightBox.Tag != null)
        {
            _syncingInspector = true;
            NodeWidthBox.Text = node.Width.ToString("0", CultureInfo.InvariantCulture);
            NodeHeightBox.Text = node.Height.ToString("0", CultureInfo.InvariantCulture);
            NodeWidthBox.Tag = null;
            NodeHeightBox.Tag = null;
            _syncingInspector = false;
        }
    }

    private void NodeFlip_Click(object sender, RoutedEventArgs e)
    {
        if (_syncingInspector) return;
        var node = GetSingleSelectedNode();
        if (node == null) return;
        PushCustomUndo();
        node.FlipHorizontal = NodeFlipCheck.IsChecked == true;
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void FlushPendingNodeGroupCommit()
    {
        if (!_nodeGroupDirty) return;
        _nodeGroupDirty = false;
        CustomDiagramEngine.RefitExplicitGroups(CustomCanvas.Document);
        CustomDiagramEngine.RefitAutoFitGroups(CustomCanvas.Document);
        CustomCanvas.RefreshVisual();
    }

    private void NodeGroupBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncingInspector || !_nodeGroupDirty) return;
        FlushPendingNodeGroupCommit();
    }

    private void ApplyMultiGroup_Click(object sender, RoutedEventArgs e)
    {
        if (CustomCanvas.SelectedNodeIds.Count == 0) return;
        PushCustomUndo();
        string g = MultiGroupBox.Text.Trim();
        foreach (var n in CustomCanvas.Document.Nodes.Where(n => CustomCanvas.SelectedNodeIds.Contains(n.Id)))
            n.Group = g;
        CustomDiagramEngine.RefitExplicitGroups(CustomCanvas.Document);
        _app.MarkCustomDiagramDirty();
        CustomCanvas.RefreshVisual();
    }

    private void WireProp_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncingInspector) return;
        var wire = GetSelectedWire();
        if (wire == null) return;
        PushCoalescedTextUndo($"wire_prop:{wire.Id}");
        wire.Label = WireLabelBox.Text;
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void WireKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingInspector) return;
        var wire = GetSelectedWire();
        if (wire == null || WireKindCombo.SelectedIndex < 0) return;
        var next = (DiagramWireKind)Math.Clamp(WireKindCombo.SelectedIndex, 0, 4);
        if (wire.Kind == next) return;
        PushCustomUndo();
        wire.Kind = next;
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void WireOrtho_Click(object sender, RoutedEventArgs e)
    {
        if (_syncingInspector) return;
        var wire = GetSelectedWire();
        if (wire == null) return;
        PushCustomUndo();
        wire.Orthogonal = WireOrthoCheck.IsChecked == true;
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void ReverseWire_Click(object sender, RoutedEventArgs e)
    {
        var wire = GetSelectedWire();
        if (wire == null) return;
        PushCustomUndo();
        (wire.FromNodeId, wire.ToNodeId) = (wire.ToNodeId, wire.FromNodeId);
        (wire.FromPort, wire.ToPort) = (wire.ToPort, wire.FromPort);
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void AddGroupBox_Click(object sender, RoutedEventArgs e)
    {
        CustomCanvas.AddGroupBox();
        CustomCanvas.Focus();
        SyncInspector();
        GroupTitleBox.Focus();
        GroupTitleBox.SelectAll();
    }

    private void GroupProp_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncingInspector) return;
        var box = GetSelectedGroupBox();
        if (box == null) return;
        PushCoalescedTextUndo($"grp_title:{box.Id}");
        // Snapshot member node IDs ONCE at the start of renaming this group box so clearing the box to ""
        // or typing an intermediate prefix matching another group never detaches members or hijacks unrelated groups.
        if (!string.Equals(_renamingGroupBoxId, box.Id, StringComparison.Ordinal) || _renamingGroupMemberIds == null)
        {
            string initialTitle = box.Title.Trim();
            _renamingGroupBoxId = box.Id;
            _renamingGroupMemberIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in CustomCanvas.Document.Nodes)
            {
                double cx = n.X + n.Width * 0.5, cy = n.Y + n.Height * 0.5;
                bool inside = cx >= box.X && cx <= box.X + box.Width && cy >= box.Y && cy <= box.Y + box.Height;
                if (inside || (!string.IsNullOrEmpty(initialTitle) && string.Equals(n.Group?.Trim(), initialTitle, StringComparison.OrdinalIgnoreCase)))
                    _renamingGroupMemberIds.Add(n.Id);
            }
        }
        string newTitle = GroupTitleBox.Text;
        box.Title = newTitle;
        string trimmedNew = newTitle.Trim();
        foreach (var n in CustomCanvas.Document.Nodes)
        {
            if (_renamingGroupMemberIds.Contains(n.Id))
                n.Group = trimmedNew;
        }
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void GroupColor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingInspector) return;
        var box = GetSelectedGroupBox();
        int idx = GroupColorCombo.SelectedIndex;
        if (box == null || idx < 0 || idx >= GroupColorKeys.Length) return;
        string key = GroupColorKeys[idx];
        if (box.ColorKey == key) return;
        PushCustomUndo();
        box.ColorKey = key;
        _app.MarkCustomDiagramDirty();
        CustomCanvas.InvalidateVisual();
    }

    private void GroupAutoFit_Click(object sender, RoutedEventArgs e)
    {
        if (_syncingInspector) return;
        var box = GetSelectedGroupBox();
        if (box == null) return;
        PushCustomUndo();
        box.AutoFit = GroupAutoFitCheck.IsChecked == true;
        if (box.AutoFit)
            CustomDiagramEngine.FitGroupBoxToContents(CustomCanvas.Document, box);
        _app.MarkCustomDiagramDirty();
        CustomCanvas.RefreshVisual();
        SyncInspector();
    }

    private void GroupSize_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncingInspector) return;
        var box = GetSelectedGroupBox();
        if (box == null) return;
        bool wValid = double.TryParse(GroupWidthBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && double.IsFinite(w) && w >= 120 && w <= 2400;
        bool hValid = double.TryParse(GroupHeightBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double h) && double.IsFinite(h) && h >= 90 && h <= 1600;
        GroupWidthBox.Tag = wValid ? null : "Invalid";
        GroupHeightBox.Tag = hValid ? null : "Invalid";
        bool wChanged = wValid && Math.Abs(w - box.Width) > 0.5;
        bool hChanged = hValid && Math.Abs(h - box.Height) > 0.5;
        if (!wChanged && !hChanged) return;

        PushCoalescedTextUndo($"grp_size:{box.Id}");
        if (wChanged) box.Width = w;
        if (hChanged) box.Height = h;
        box.AutoFit = false;
        _syncingInspector = true;
        GroupAutoFitCheck.IsChecked = false;
        _syncingInspector = false;
        CustomCanvas.RefreshVisual();
        _app.MarkCustomDiagramDirty(fullNotify: true);
    }

    private void GroupSize_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncingInspector) return;
        var box = GetSelectedGroupBox();
        if (box == null) return;
        if (GroupWidthBox.Tag != null || GroupHeightBox.Tag != null)
        {
            _syncingInspector = true;
            GroupWidthBox.Text = box.Width.ToString("0", CultureInfo.InvariantCulture);
            GroupHeightBox.Text = box.Height.ToString("0", CultureInfo.InvariantCulture);
            GroupWidthBox.Tag = null;
            GroupHeightBox.Tag = null;
            _syncingInspector = false;
        }
    }

    private void FitGroupBox_Click(object sender, RoutedEventArgs e)
    {
        var box = GetSelectedGroupBox();
        if (box == null) return;
        var liveDoc = CustomCanvas.Document;
        var probeDoc = liveDoc.Clone();
        var probeBox = probeDoc.Groups.FirstOrDefault(g => g.Id == box.Id);
        bool fitOk = probeBox != null && CustomDiagramEngine.FitGroupBoxToContents(probeDoc, probeBox);
        bool groupChanged = fitOk && probeDoc.Nodes.Count == liveDoc.Nodes.Count
            && probeDoc.Nodes.Where((pn, i) => !string.Equals(pn.Group, liveDoc.Nodes[i].Group, StringComparison.Ordinal)).Any();
        bool changed = !box.AutoFit || groupChanged || (fitOk && (Math.Abs(probeBox!.X - box.X) > 0.1 || Math.Abs(probeBox.Y - box.Y) > 0.1
            || Math.Abs(probeBox.Width - box.Width) > 0.1 || Math.Abs(probeBox.Height - box.Height) > 0.1));
        if (!changed) return;

        PushCustomUndo();
        box.AutoFit = true;
        if (fitOk)
            CustomDiagramEngine.FitGroupBoxToContents(liveDoc, box);
        _app.MarkCustomDiagramDirty();
        CustomCanvas.RefreshVisual();
        SyncInspector();
    }

    private void DupSelected_Click(object s, RoutedEventArgs e) => CustomCanvas.DuplicateSelection();
    private void DelSelected_Click(object s, RoutedEventArgs e) => CustomCanvas.DeleteSelection();
}
