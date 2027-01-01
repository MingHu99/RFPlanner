using System.Globalization;
using RFPlanner.Core.Models;

namespace RFPlanner.Core.Engines;

/// <summary>Structured summary of incremental custom-diagram synchronization against the active RF chain.</summary>
public sealed class CustomDiagramSyncResult
{
    public int UpdatedCount { get; set; }
    public int AddedCount { get; set; }
    public int RemovedOrphanCount { get; set; }
    public List<string> MissingStageIds { get; } = [];
    public List<string> OrphanNodeIds { get; } = [];
    public bool HasTopologyChanges => MissingStageIds.Count > 0 || OrphanNodeIds.Count > 0;
}

public static partial class CustomDiagramEngine
{
    /// <summary>
    /// Incrementally updates RF parameters, titles, frequencies, groups, and LO annotations on nodes linked
    /// to the active chain without resetting node positions, wires, or hand-drawn power/FPGA/PLL blocks.
    /// </summary>
    public static int SyncLinkedNodesFromChain(CustomDiagramDocument doc, ChainProject project, EvaluationResult eval)
        => SyncLinkedNodesIncremental(doc, project, eval, addMissingStages: false, removeOrphanNodes: false).UpdatedCount;

    /// <summary>
    /// Inspects and synchronizes linked RF chain nodes incrementally. Optionally appends newly added chain stages
    /// (plus mixer LO blocks) and removes orphaned nodes belonging to deleted stages while preserving manual layout.
    /// </summary>
    public static CustomDiagramSyncResult SyncLinkedNodesIncremental(
        CustomDiagramDocument doc,
        ChainProject project,
        EvaluationResult eval,
        bool addMissingStages,
        bool removeOrphanNodes)
    {
        var result = new CustomDiagramSyncResult();
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;
        var stageById = new Dictionary<string, StageResult>(StringComparer.Ordinal);
        foreach (var s in eval.Stages) if (!string.IsNullOrEmpty(s.Id)) stageById.TryAdd(s.Id, s);
        var modelById = new Dictionary<string, Stage>(StringComparer.Ordinal);
        foreach (var s in project.Stages) if (!string.IsNullOrEmpty(s.Id)) modelById.TryAdd(s.Id, s);

        var linkedStageIdsInDoc = new HashSet<string>(StringComparer.Ordinal);
        var orphanNodeSet = new HashSet<string>(StringComparer.Ordinal);

        foreach (var node in doc.Nodes)
        {
            if (node.UnlinkedFromChain && string.IsNullOrEmpty(node.StageId))
                continue;

            if (node.StageId == "__IN__" || (string.IsNullOrEmpty(node.StageId) && node.Symbol == DiagramSymbolKind.RfPort && (node.Title == "RF IN" || node.Title == "TX IN")))
            {
                node.StageId = "__IN__";
                node.Title = isTx ? "TX IN" : "RF IN";
                node.Subtitle = CascadeEngine.FormatFreq(sum.EffectiveFreqMhz);
                node.ParamText = FormattableString.Invariant($"{sum.EffectivePinDbm:+0.0;-0.0;0.0} dBm");
                result.UpdatedCount++;
                continue;
            }
            if (node.StageId == "__OUT__" || (string.IsNullOrEmpty(node.StageId) && node.Symbol == DiagramSymbolKind.RfPort && (node.Title == "RF OUT" || node.Title == "IF / RF OUT")))
            {
                node.StageId = "__OUT__";
                node.Title = isTx ? "RF OUT" : "IF / RF OUT";
                node.Subtitle = CascadeEngine.FormatFreq(sum.FinalFreqMhz);
                node.ParamText = FormattableString.Invariant($"{sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm");
                result.UpdatedCount++;
                continue;
            }

            if (!string.IsNullOrEmpty(node.StageId) && node.StageId.StartsWith("__LO__", StringComparison.Ordinal))
            {
                string mixStageId = node.StageId[6..];
                if (stageById.TryGetValue(mixStageId, out var mixRes) && modelById.TryGetValue(mixStageId, out var mixModel) && mixModel.Mixer != null)
                {
                    double loMhz = mixRes.EffectiveLoFreqMhz ?? mixModel.Mixer.LoFreqMhz;
                    node.Subtitle = CascadeEngine.FormatFreq(loMhz);
                    node.ParamText = mixRes.Bypassed
                        ? "BYPASS"
                        : FormattableString.Invariant($"{mixModel.Mixer.LoDriveDbm:+0.0;-0.0;0.0} dBm");
                    foreach (var w in doc.Wires.Where(w => w.FromNodeId == node.Id && w.Kind == DiagramWireKind.LoFeed))
                        w.Label = $"LO {CascadeEngine.FormatFreq(loMhz)}";
                    result.UpdatedCount++;
                }
                else
                {
                    orphanNodeSet.Add(node.Id);
                }
                continue;
            }

            bool isRfChainSymbol = node.Symbol is DiagramSymbolKind.Lna or DiagramSymbolKind.Pa
                or DiagramSymbolKind.Mixer or DiagramSymbolKind.Bpf or DiagramSymbolKind.Lpf
                or DiagramSymbolKind.Hpf or DiagramSymbolKind.SwitchFilterBank or DiagramSymbolKind.Attenuator
                or DiagramSymbolKind.Dsa or DiagramSymbolKind.Equalizer or DiagramSymbolKind.Switch
                or DiagramSymbolKind.Splitter or DiagramSymbolKind.Coupler or DiagramSymbolKind.Limiter;

            StageResult? matched = null;
            if (!string.IsNullOrEmpty(node.StageId))
            {
                if (stageById.TryGetValue(node.StageId, out var byId))
                    matched = byId;
                else
                    orphanNodeSet.Add(node.Id);
            }
            else if (!node.UnlinkedFromChain && isRfChainSymbol && !string.IsNullOrEmpty(node.Title) && node.Title.StartsWith("S", StringComparison.Ordinal) && node.Title.Length >= 3)
            {
                int sp = node.Title.IndexOf(' ');
                if (sp > 1 && int.TryParse(node.Title[1..sp], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 1 && idx <= eval.Stages.Count)
                {
                    matched = eval.Stages[idx - 1];
                    node.StageId = matched.Id;
                }
            }

            if (matched != null)
            {
                linkedStageIdsInDoc.Add(matched.Id);
                node.Symbol = MapStageToSymbol(matched);
                node.Group = matched.Group ?? "";
                node.Title = $"S{matched.Index} {matched.Name}";
                node.Subtitle = matched.PartNumber;
                node.ParamText = FormatStageParamText(matched, isTx);
                result.UpdatedCount++;
            }
        }

        // Identify stages present in the chain but missing from the diagram
        var missingStages = new List<StageResult>();
        foreach (var sr in eval.Stages)
        {
            if (!string.IsNullOrEmpty(sr.Id) && !linkedStageIdsInDoc.Contains(sr.Id))
            {
                result.MissingStageIds.Add(sr.Id);
                missingStages.Add(sr);
            }
        }
        result.OrphanNodeIds.AddRange(orphanNodeSet);

        // Optionally remove orphaned nodes and their attached wires
        if (removeOrphanNodes && orphanNodeSet.Count > 0)
        {
            result.RemovedOrphanCount = doc.Nodes.RemoveAll(n => orphanNodeSet.Contains(n.Id));
            doc.Wires.RemoveAll(w => orphanNodeSet.Contains(w.FromNodeId) || orphanNodeSet.Contains(w.ToNodeId));
        }

        // Optionally append newly added chain stages in a tidy row below/right without disturbing existing layout
        if (addMissingStages && missingStages.Count > 0)
        {
            var rfNodes = doc.Nodes.Where(n => !string.IsNullOrEmpty(n.StageId) && n.StageId != "__IN__" && n.StageId != "__OUT__" && !n.StageId.StartsWith("__LO__", StringComparison.Ordinal)).ToList();
            double startX = rfNodes.Count > 0 ? rfNodes.Min(n => n.X) : 140.0;
            double baseY = rfNodes.Count > 0 ? rfNodes.Max(n => n.Y + n.Height) + 90.0 : 220.0;
            double cursorX = startX;

            foreach (var sr in missingStages)
            {
                var added = new DiagramNode
                {
                    Id = $"n-{Guid.NewGuid().ToString("N")[..6]}",
                    StageId = sr.Id,
                    Symbol = MapStageToSymbol(sr),
                    Group = sr.Group ?? "",
                    Title = $"S{sr.Index} {sr.Name}",
                    Subtitle = sr.PartNumber ?? "",
                    ParamText = FormatStageParamText(sr, isTx),
                    X = cursorX,
                    Y = baseY,
                    Width = 104,
                    Height = 62
                };
                doc.Nodes.Add(added);
                result.AddedCount++;

                if (modelById.TryGetValue(sr.Id, out var model) && model.Mixer != null)
                {
                    double loMhz = sr.EffectiveLoFreqMhz ?? model.Mixer.LoFreqMhz;
                    var loNode = new DiagramNode
                    {
                        Id = $"n-lo-{Guid.NewGuid().ToString("N")[..5]}",
                        StageId = $"__LO__{sr.Id}",
                        Symbol = DiagramSymbolKind.LoSource,
                        Group = sr.Group ?? "",
                        Title = $"LO (S{sr.Index})",
                        Subtitle = CascadeEngine.FormatFreq(loMhz),
                        ParamText = sr.Bypassed ? "BYPASS" : FormattableString.Invariant($"{model.Mixer.LoDriveDbm:+0.0;-0.0;0.0} dBm"),
                        X = cursorX + 10,
                        Y = baseY + 115,
                        Width = 84,
                        Height = 52
                    };
                    doc.Nodes.Add(loNode);
                    doc.Wires.Add(new DiagramWire
                    {
                        Id = $"w-{Guid.NewGuid().ToString("N")[..6]}",
                        FromNodeId = loNode.Id,
                        FromPort = DiagramPortSide.Top,
                        ToNodeId = added.Id,
                        ToPort = DiagramPortSide.Bottom,
                        Kind = DiagramWireKind.LoFeed,
                        Label = $"LO {CascadeEngine.FormatFreq(loMhz)}",
                        Orthogonal = true
                    });
                }

                cursorX += 146;
            }
            RefitAutoFitGroups(doc);
        }

        if (result.UpdatedCount > 0 || result.AddedCount > 0 || result.RemovedOrphanCount > 0)
            doc.Subtitle = FormatDiagramSubtitle(sum);

        return result;
    }
}
