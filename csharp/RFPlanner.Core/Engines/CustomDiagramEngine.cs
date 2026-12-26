using System.Globalization;
using RFPlanner.Core.Models;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.Core.Engines;

/// <summary>
/// Creation, chain-import, alignment, and smart one-click Auto-Arrange ("一键整理") engine
/// for user-editable custom RF system block diagrams.
/// </summary>
public static class CustomDiagramEngine
{
    public const double GridStep = 20.0;

    public static double Snap(double v, double grid = GridStep) =>
        Math.Round(v / grid) * grid;

    public static CustomDiagramDocument CreateBlank(string? title = null) => new()
    {
        Title = string.IsNullOrWhiteSpace(title) ? Pick("新建射频系统原理框图", "New RF Block Diagram") : title.Trim(),
        Subtitle = "",
        ShowGrid = true,
        SnapToGrid = true,
        ShowGroups = true
    };

    /// <summary>
    /// Converts the active RF chain project into a fully editable custom block diagram
    /// (including RF IN/OUT ports, IEEE symbols, parameter annotations, group boxes, and LO feeds).
    /// </summary>
    public static CustomDiagramDocument ImportFromChain(ChainProject project, EvaluationResult eval)
    {
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;
        var doc = new CustomDiagramDocument
        {
            Title = $"{project.Config.Name} — {Pick("可编辑原理框图", "Editable Block Diagram")}",
            Subtitle = FormatDiagramSubtitle(sum),
            ShowGrid = true,
            SnapToGrid = true,
            ShowGroups = true
        };

        int nextNode = 1;
        int nextWire = 1;
        string NewNodeId() => $"n{nextNode++}";
        string NewWireId() => $"w{nextWire++}";

        var inPort = new DiagramNode
        {
            Id = NewNodeId(),
            StageId = "__IN__",
            Symbol = DiagramSymbolKind.RfPort,
            Title = isTx ? "TX IN" : "RF IN",
            Subtitle = CascadeEngine.FormatFreq(sum.EffectiveFreqMhz),
            ParamText = FormattableString.Invariant($"{sum.EffectivePinDbm:+0.0;-0.0;0.0} dBm"),
            Width = 86,
            Height = 52
        };
        doc.Nodes.Add(inPort);

        string prevId = inPort.Id;
        for (int i = 0; i < eval.Stages.Count; i++)
        {
            var st = eval.Stages[i];
            var sym = MapStageToSymbol(st);
            var meta = DiagramSymbolCatalog.Get(sym);
            string param = FormatStageParamText(st, isTx);
            var node = new DiagramNode
            {
                Id = NewNodeId(),
                StageId = st.Id,
                Symbol = sym,
                Title = $"S{st.Index} {st.Name}",
                Subtitle = st.PartNumber,
                ParamText = param,
                Group = st.Group,
                Width = meta.DefaultWidth,
                Height = meta.DefaultHeight
            };
            doc.Nodes.Add(node);

            doc.Wires.Add(new DiagramWire
            {
                Id = NewWireId(),
                FromNodeId = prevId,
                FromPort = DiagramPortSide.Right,
                ToNodeId = node.Id,
                ToPort = DiagramPortSide.Left,
                Kind = DiagramWireKind.RfSignal,
                Orthogonal = true
            });

            if (st.Kind == StageKind.Mixer && !st.Bypassed && i < project.Stages.Count && project.Stages[i].Mixer != null)
            {
                double loMhz = st.EffectiveLoFreqMhz ?? project.Stages[i].Mixer!.LoFreqMhz;
                var loMeta = DiagramSymbolCatalog.Get(DiagramSymbolKind.LoSource);
                var loNode = new DiagramNode
                {
                    Id = NewNodeId(),
                    StageId = $"__LO__{st.Id}",
                    Symbol = DiagramSymbolKind.LoSource,
                    Title = Pick("本振源 LO", "LO Source"),
                    Subtitle = CascadeEngine.FormatFreq(loMhz),
                    ParamText = FormattableString.Invariant($"{project.Stages[i].Mixer!.LoDriveDbm:+0.0;-0.0;0.0} dBm"),
                    Width = loMeta.DefaultWidth,
                    Height = loMeta.DefaultHeight
                };
                doc.Nodes.Add(loNode);
                doc.Wires.Add(new DiagramWire
                {
                    Id = NewWireId(),
                    FromNodeId = loNode.Id,
                    FromPort = DiagramPortSide.Top,
                    ToNodeId = node.Id,
                    ToPort = DiagramPortSide.Bottom,
                    Label = $"LO {CascadeEngine.FormatFreq(loMhz)}",
                    Kind = DiagramWireKind.LoFeed,
                    Orthogonal = true
                });
            }

            prevId = node.Id;
        }

        var outPort = new DiagramNode
        {
            Id = NewNodeId(),
            StageId = "__OUT__",
            Symbol = DiagramSymbolKind.RfPort,
            Title = isTx ? "RF OUT" : "IF / RF OUT",
            Subtitle = CascadeEngine.FormatFreq(sum.FinalFreqMhz),
            ParamText = FormattableString.Invariant($"{sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm"),
            Width = 92,
            Height = 52
        };
        doc.Nodes.Add(outPort);
        doc.Wires.Add(new DiagramWire
        {
            Id = NewWireId(),
            FromNodeId = prevId,
            FromPort = DiagramPortSide.Right,
            ToNodeId = outPort.Id,
            ToPort = DiagramPortSide.Left,
            Kind = DiagramWireKind.RfSignal,
            Orthogonal = true
        });

        AutoArrange(doc);
        return doc;
    }

    /// <summary>
    /// Incrementally updates RF parameters, titles, frequencies, and LO annotations on nodes linked
    /// to the active chain without resetting node positions, wires, or hand-drawn power/FPGA/PLL blocks.
    /// </summary>
    public static int SyncLinkedNodesFromChain(CustomDiagramDocument doc, ChainProject project, EvaluationResult eval)
    {
        var sum = eval.Summary;
        bool isTx = sum.Direction == ChainDirection.Transmit;
        var stageById = new Dictionary<string, StageResult>(StringComparer.Ordinal);
        foreach (var s in eval.Stages) if (!string.IsNullOrEmpty(s.Id)) stageById.TryAdd(s.Id, s);
        var modelById = new Dictionary<string, Stage>(StringComparer.Ordinal);
        foreach (var s in project.Stages) if (!string.IsNullOrEmpty(s.Id)) modelById.TryAdd(s.Id, s);
        int updated = 0;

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
                updated++;
                continue;
            }
            if (node.StageId == "__OUT__" || (string.IsNullOrEmpty(node.StageId) && node.Symbol == DiagramSymbolKind.RfPort && (node.Title == "RF OUT" || node.Title == "IF / RF OUT")))
            {
                node.StageId = "__OUT__";
                node.Title = isTx ? "RF OUT" : "IF / RF OUT";
                node.Subtitle = CascadeEngine.FormatFreq(sum.FinalFreqMhz);
                node.ParamText = FormattableString.Invariant($"{sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm");
                updated++;
                continue;
            }

            if (!string.IsNullOrEmpty(node.StageId) && node.StageId.StartsWith("__LO__", StringComparison.Ordinal))
            {
                string mixStageId = node.StageId[6..];
                if (stageById.TryGetValue(mixStageId, out var mixRes) && modelById.TryGetValue(mixStageId, out var mixModel) && mixModel.Mixer != null)
                {
                    double loMhz = mixRes.EffectiveLoFreqMhz ?? mixModel.Mixer.LoFreqMhz;
                    node.Subtitle = CascadeEngine.FormatFreq(loMhz);
                    node.ParamText = FormattableString.Invariant($"{mixModel.Mixer.LoDriveDbm:+0.0;-0.0;0.0} dBm");
                    foreach (var w in doc.Wires.Where(w => w.FromNodeId == node.Id && w.Kind == DiagramWireKind.LoFeed))
                        w.Label = $"LO {CascadeEngine.FormatFreq(loMhz)}";
                    updated++;
                }
                continue;
            }

            bool isRfChainSymbol = node.Symbol is DiagramSymbolKind.Lna or DiagramSymbolKind.Pa
                or DiagramSymbolKind.Mixer or DiagramSymbolKind.Bpf or DiagramSymbolKind.Lpf
                or DiagramSymbolKind.Hpf or DiagramSymbolKind.SwitchFilterBank or DiagramSymbolKind.Attenuator
                or DiagramSymbolKind.Dsa or DiagramSymbolKind.Equalizer or DiagramSymbolKind.Switch
                or DiagramSymbolKind.Splitter or DiagramSymbolKind.Coupler or DiagramSymbolKind.Limiter;

            StageResult? matched = null;
            if (!string.IsNullOrEmpty(node.StageId) && stageById.TryGetValue(node.StageId, out var byId))
            {
                matched = byId;
            }
            else if (!node.UnlinkedFromChain && isRfChainSymbol && string.IsNullOrEmpty(node.StageId) && !string.IsNullOrEmpty(node.Title) && node.Title.StartsWith("S", StringComparison.Ordinal) && node.Title.Length >= 3)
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
                node.Symbol = MapStageToSymbol(matched);
                node.Title = $"S{matched.Index} {matched.Name}";
                node.Subtitle = matched.PartNumber;
                node.ParamText = FormatStageParamText(matched, sum.Direction == ChainDirection.Transmit);
                updated++;
            }
        }

        if (updated > 0)
        {
            doc.Subtitle = FormatDiagramSubtitle(sum);
        }
        return updated;
    }

    public static string FormatDiagramSubtitle(ChainSummary sum)
    {
        if (sum.Direction == ChainDirection.Transmit)
        {
            string ip3Part = sum.TotalOip3Dbm.HasValue ? FormattableString.Invariant($"  |  OIP3 {sum.TotalOip3Dbm.Value:F1} dBm") : "";
            string paePart = sum.PaePct.HasValue ? FormattableString.Invariant($"  |  PAE {sum.PaePct.Value:F1}%") : "";
            return FormattableString.Invariant($"{sum.ActiveStateName}  |  {CascadeEngine.FormatFreq(sum.EffectiveFreqMhz)} → {CascadeEngine.FormatFreq(sum.FinalFreqMhz)}  |  Gain {sum.TotalGainDb:+0.0;-0.0;0.0} dB  |  Pout {sum.OutputPowerDbm:+0.0;-0.0;0.0} dBm{ip3Part}{paePart}");
        }
        return FormattableString.Invariant($"{sum.ActiveStateName}  |  {CascadeEngine.FormatFreq(sum.EffectiveFreqMhz)} → {CascadeEngine.FormatFreq(sum.FinalFreqMhz)}  |  Gain {sum.TotalGainDb:+0.0;-0.0;0.0} dB  |  NF {sum.TotalNfDb:F2} dB");
    }

    public static string FormatStageParamText(StageResult st, bool isTx)
    {
        if (st.Bypassed) return "BYPASS";
        if (isTx)
        {
            return st.StageOip3Dbm.HasValue
                ? FormattableString.Invariant($"G {st.StageGainDb:+0.0;-0.0;0.0} / OIP3 {st.StageOip3Dbm.Value:F1}")
                : FormattableString.Invariant($"G {st.StageGainDb:+0.0;-0.0;0.0} / Pout {st.PoutDbm:+0.0;-0.0;0.0}");
        }
        return FormattableString.Invariant($"G {st.StageGainDb:+0.0;-0.0;0.0} / NF {st.StageNfDb:F2}");
    }

    public static DiagramSymbolKind MapStageToSymbol(StageResult st) => st.Kind switch
    {
        StageKind.Amplifier => st.Name.Contains("功放") || st.Name.Contains("功率放大")
            || st.Name.Contains("PA", StringComparison.OrdinalIgnoreCase)
            || st.Name.Contains("Power Amp", StringComparison.OrdinalIgnoreCase)
            ? DiagramSymbolKind.Pa
            : DiagramSymbolKind.Lna,
        StageKind.Mixer => DiagramSymbolKind.Mixer,
        StageKind.Filter => st.EffectiveFilterType switch
        {
            FilterType.LowPass => DiagramSymbolKind.Lpf,
            FilterType.HighPass => DiagramSymbolKind.Hpf,
            _ => DiagramSymbolKind.Bpf
        },
        StageKind.SwitchFilterBank => DiagramSymbolKind.SwitchFilterBank,
        StageKind.Attenuator => st.EffectiveAttenuatorType.IsTunable()
            ? DiagramSymbolKind.Dsa
            : DiagramSymbolKind.Attenuator,
        StageKind.Equalizer => DiagramSymbolKind.Equalizer,
        StageKind.Switch => DiagramSymbolKind.Switch,
        StageKind.Splitter => DiagramSymbolKind.Splitter,
        StageKind.Coupler => DiagramSymbolKind.Coupler,
        StageKind.Limiter => DiagramSymbolKind.Limiter,
        _ => DiagramSymbolKind.SubBlock
    };

    /// <summary>
    /// Smart one-click Auto-Arrange ("一键整理"):
    /// 1. Separates auxiliary LO/REF source branches &amp; annotation notes from the main RF signal path.
    /// 2. Topologically layers connected RF paths left-to-right (breaking cycles cleanly) and preserves
    ///    vertical branch ordering to minimize wire crossings.
    /// 3. Places LO / CrystalRef sources directly beneath their target Mixer / Multiplier with Top->Bottom arrows.
    /// 4. Packs disconnected nodes neatly onto aligned rows without overlapping.
    /// 5. Auto-routes wire port anchors (Right->Left, Top->Bottom, etc.) and snaps everything to a clean 20px grid.
    /// </summary>
    public static void AutoArrange(CustomDiagramDocument doc)
    {
        doc.Nodes.RemoveAll(n => n == null);
        doc.Wires.RemoveAll(w => w == null);
        doc.Groups.RemoveAll(g => g == null);
        if (doc.Nodes.Count == 0) return;

        // Sanitize empty or duplicate node IDs up-front so dictionary lookups never throw ArgumentException
        var nodeById = new Dictionary<string, DiagramNode>(StringComparer.Ordinal);
        int genId = 1;
        foreach (var n in doc.Nodes)
        {
            if (string.IsNullOrWhiteSpace(n.Id) || nodeById.ContainsKey(n.Id))
            {
                string nextId = $"n{genId++}";
                while (nodeById.ContainsKey(nextId)) nextId = $"n{genId++}";
                n.Id = nextId;
            }
            nodeById[n.Id] = n;
        }
        // Prune dangling wires safely before layout
        doc.Wires.RemoveAll(w => string.IsNullOrWhiteSpace(w.FromNodeId) || string.IsNullOrWhiteSpace(w.ToNodeId)
            || !nodeById.ContainsKey(w.FromNodeId) || !nodeById.ContainsKey(w.ToNodeId) || w.FromNodeId == w.ToNodeId);

        // Identify auxiliary bottom-fed nodes (e.g. LO source / CrystalRef feeding into a mixer/multiplier)
        var auxTargetByNode = new Dictionary<string, string>();
        var auxChildrenByTarget = new Dictionary<string, List<string>>();
        var noteNodes = doc.Nodes.Where(n => n.Symbol == DiagramSymbolKind.Note && !doc.Wires.Any(w => w.FromNodeId == n.Id || w.ToNodeId == n.Id)).ToList();
        var noteIdSet = noteNodes.Select(n => n.Id).ToHashSet();

        foreach (var node in doc.Nodes)
        {
            if (noteIdSet.Contains(node.Id)) continue;
            var outWires = doc.Wires.Where(w => w.FromNodeId == node.Id).ToList();
            var inWires = doc.Wires.Where(w => w.ToNodeId == node.Id).ToList();
            bool isLoLike = node.Symbol is DiagramSymbolKind.LoSource or DiagramSymbolKind.CrystalRef;
            if (outWires.Count == 1 && (outWires[0].Kind == DiagramWireKind.LoFeed || (isLoLike && inWires.Count == 0)))
            {
                string targetId = outWires[0].ToNodeId;
                if (nodeById.TryGetValue(targetId, out var target) && target.Symbol is not (DiagramSymbolKind.LoSource or DiagramSymbolKind.CrystalRef))
                {
                    auxTargetByNode[node.Id] = targetId;
                    if (!auxChildrenByTarget.TryGetValue(targetId, out var list))
                    {
                        list = new List<string>();
                        auxChildrenByTarget[targetId] = list;
                    }
                    list.Add(node.Id);
                }
            }
        }

        // Also pull CrystalRef nodes feeding an aux LoSource into a 2nd-level chain beneath LO
        var subAuxByParent = new Dictionary<string, List<string>>();
        foreach (var node in doc.Nodes)
        {
            if (noteIdSet.Contains(node.Id) || auxTargetByNode.ContainsKey(node.Id)) continue;
            var outWires = doc.Wires.Where(w => w.FromNodeId == node.Id).ToList();
            var inWires = doc.Wires.Where(w => w.ToNodeId == node.Id).ToList();
            if (outWires.Count == 1 && inWires.Count == 0 && auxTargetByNode.ContainsKey(outWires[0].ToNodeId))
            {
                string parentLoId = outWires[0].ToNodeId;
                auxTargetByNode[node.Id] = parentLoId;
                if (!subAuxByParent.TryGetValue(parentLoId, out var list))
                {
                    list = new List<string>();
                    subAuxByParent[parentLoId] = list;
                }
                list.Add(node.Id);
            }
        }

        var mainNodes = doc.Nodes.Where(n => !auxTargetByNode.ContainsKey(n.Id) && !noteIdSet.Contains(n.Id)).ToList();
        var mainIdSet = mainNodes.Select(n => n.Id).ToHashSet();

        // Build adjacency for main RF signal path
        var outAdj = mainNodes.ToDictionary(n => n.Id, _ => new List<string>());
        var inDeg = mainNodes.ToDictionary(n => n.Id, _ => 0);
        foreach (var w in doc.Wires)
        {
            if (!mainIdSet.Contains(w.FromNodeId) || !mainIdSet.Contains(w.ToNodeId)) continue;
            if (!outAdj[w.FromNodeId].Contains(w.ToNodeId))
            {
                outAdj[w.FromNodeId].Add(w.ToNodeId);
                inDeg[w.ToNodeId]++;
            }
        }

        // Partition main nodes into connected vs completely isolated nodes
        var connectedIds = new HashSet<string>();
        foreach (var w in doc.Wires)
        {
            if (mainIdSet.Contains(w.FromNodeId) && mainIdSet.Contains(w.ToNodeId))
            {
                connectedIds.Add(w.FromNodeId);
                connectedIds.Add(w.ToNodeId);
            }
        }

        var connectedNodes = mainNodes.Where(n => connectedIds.Contains(n.Id)).ToList();
        var isolatedNodes = mainNodes.Where(n => !connectedIds.Contains(n.Id)).ToList();

        const double originCx = 120.0;
        const double originCy = 160.0;
        const double colPitch = 148.0;
        const double rowPitch = 128.0;
        const int singleRowMax = 11;

        static void PlaceCentered(DiagramNode node, double cx, double cy)
        {
            double scx = Snap(cx);
            double scy = Snap(cy);
            node.X = Math.Round(scx - node.Width * 0.5);
            node.Y = Math.Round(scy - node.Height * 0.5);
        }

        double maxBottomY = originCy + 40.0;

        if (connectedNodes.Count > 0)
        {
            // Longest-path topological column assignment (cycle-safe)
            var rank = new Dictionary<string, int>();
            var remainingIn = connectedNodes.ToDictionary(n => n.Id, n => inDeg[n.Id]);
            var queue = new Queue<string>(
                connectedNodes
                    .Where(n => remainingIn[n.Id] == 0)
                    .OrderBy(n => n.X)
                    .ThenBy(n => n.Y)
                    .Select(n => n.Id));

            foreach (var id in queue) rank[id] = 0;

            var visited = new HashSet<string>();
            while (visited.Count < connectedNodes.Count)
            {
                if (queue.Count == 0)
                {
                    var next = connectedNodes
                        .Where(n => !visited.Contains(n.Id))
                        .OrderBy(n => n.X)
                        .ThenBy(n => n.Y)
                        .First();
                    rank.TryAdd(next.Id, 0);
                    queue.Enqueue(next.Id);
                }

                string u = queue.Dequeue();
                if (!visited.Add(u)) continue;
                int ru = rank.GetValueOrDefault(u, 0);

                foreach (string v in outAdj[u])
                {
                    if (visited.Contains(v)) continue;
                    int nextRank = ru + 1;
                    if (!rank.TryGetValue(v, out int existing) || nextRank > existing)
                        rank[v] = nextRank;
                    remainingIn[v]--;
                    if (remainingIn[v] <= 0)
                        queue.Enqueue(v);
                }
            }

            // Group by column rank
            var cols = connectedNodes
                .GroupBy(n => rank.GetValueOrDefault(n.Id, 0))
                .OrderBy(g => g.Key)
                .Select(g => g.OrderBy(n => n.Y).ThenBy(n => n.X).ToList())
                .ToList();

            int maxColHeight = cols.Max(c => c.Count);
            bool singleLinearLongChain = maxColHeight == 1 && cols.Count > singleRowMax;

            if (singleLinearLongChain)
            {
                // Balanced multi-row wrap for long linear cascades (e.g. 19-stage dual conversion)
                int numRows = (int)Math.Ceiling(cols.Count / 10.0);
                int perRow = (int)Math.Ceiling(cols.Count / (double)numRows);
                double rowGap = subAuxByParent.Count > 0 ? 420.0 : (auxChildrenByTarget.Count > 0 ? 300.0 : 180.0);
                for (int idx = 0; idx < cols.Count; idx++)
                {
                    var node = cols[idx][0];
                    int r = idx / perRow;
                    int c = idx % perRow;
                    double cx = originCx + c * colPitch;
                    double cy = originCy + r * rowGap;
                    PlaceCentered(node, cx, cy);
                    maxBottomY = Math.Max(maxBottomY, node.Y + node.Height);
                }
            }
            else
            {
                double mainCenterY = Snap(originCy + Math.Max((maxColHeight - 1) * rowPitch * 0.5, 0.0));
                for (int c = 0; c < cols.Count; c++)
                {
                    var colNodes = cols[c];
                    double startY = mainCenterY - (colNodes.Count - 1) * rowPitch * 0.5;
                    for (int r = 0; r < colNodes.Count; r++)
                    {
                        var node = colNodes[r];
                        double cx = originCx + c * colPitch;
                        double cy = startY + r * rowPitch;
                        PlaceCentered(node, cx, cy);
                        maxBottomY = Math.Max(maxBottomY, node.Y + node.Height);
                    }
                }
            }
        }

        // Pack any isolated (unwired) main nodes cleanly below connected graph or from origin
        if (isolatedNodes.Count > 0)
        {
            double isoStartCy = connectedNodes.Count > 0 ? Snap(maxBottomY + 100.0) : originCy;
            var orderedIso = isolatedNodes
                .OrderBy(n => Math.Round(n.Y / 90.0))
                .ThenBy(n => n.X)
                .ToList();
            const int isoPerRow = 6;
            for (int i = 0; i < orderedIso.Count; i++)
            {
                var node = orderedIso[i];
                int r = i / isoPerRow;
                int c = i % isoPerRow;
                PlaceCentered(node, originCx + c * colPitch, isoStartCy + r * rowPitch);
                maxBottomY = Math.Max(maxBottomY, node.Y + node.Height);
            }
        }

        // Position auxiliary LO / CrystalRef nodes beneath their target nodes AFTER both connected & isolated main nodes are placed
        foreach (var (targetId, auxIds) in auxChildrenByTarget)
        {
            if (!nodeById.TryGetValue(targetId, out var target)) continue;
            double targetCx = target.X + target.Width * 0.5;
            double targetCy = target.Y + target.Height * 0.5;
            double auxCy = Snap(targetCy + 140.0);
            double span = (auxIds.Count - 1) * 120.0;
            for (int i = 0; i < auxIds.Count; i++)
            {
                var aux = nodeById[auxIds[i]];
                double ax = targetCx - span * 0.5 + i * 120.0;
                PlaceCentered(aux, ax, auxCy);
                maxBottomY = Math.Max(maxBottomY, aux.Y + aux.Height);

                if (subAuxByParent.TryGetValue(aux.Id, out var subIds))
                {
                    double subCy = Snap(auxCy + 120.0);
                    double subSpan = (subIds.Count - 1) * 120.0;
                    for (int j = 0; j < subIds.Count; j++)
                    {
                        var sub = nodeById[subIds[j]];
                        double sx = (aux.X + aux.Width * 0.5) - subSpan * 0.5 + j * 120.0;
                        PlaceCentered(sub, sx, subCy);
                        maxBottomY = Math.Max(maxBottomY, sub.Y + sub.Height);
                    }
                }
            }
        }

        // Place free-floating Note blocks neatly along the bottom margin
        if (noteNodes.Count > 0)
        {
            double noteY = Snap(maxBottomY + 56.0);
            double noteX = 68.0;
            foreach (var note in noteNodes.OrderBy(n => n.X))
            {
                note.X = Math.Round(noteX);
                note.Y = noteY;
                noteX += note.Width + 24.0;
            }
        }

        // Normalize negative/tight margins uniformly (preserves exact centerlines!)
        double minX = doc.Nodes.Min(n => n.X);
        double minY = doc.Nodes.Min(n => n.Y);
        double shiftX = minX < 60.0 ? Snap(60.0 - minX) : 0.0;
        double shiftY = minY < 100.0 ? Snap(100.0 - minY) : 0.0;
        if (Math.Abs(shiftX) > 0.1 || Math.Abs(shiftY) > 0.1)
        {
            foreach (var n in doc.Nodes)
            {
                n.X += shiftX;
                n.Y += shiftY;
            }
        }

        // Auto-select optimal orthogonal port sides based on final relative geometry
        foreach (var w in doc.Wires)
        {
            var a = nodeById[w.FromNodeId];
            var b = nodeById[w.ToNodeId];
            double ax = a.X + a.Width * 0.5, ay = a.Y + a.Height * 0.5;
            double bx = b.X + b.Width * 0.5, by = b.Y + b.Height * 0.5;
            double dx = bx - ax;
            double dy = by - ay;

            w.Orthogonal = true;
            if (w.Kind == DiagramWireKind.LoFeed || (Math.Abs(dx) <= 40.0 && Math.Abs(dy) > 40.0))
            {
                if (dy < 0)
                {
                    w.FromPort = DiagramPortSide.Top;
                    w.ToPort = DiagramPortSide.Bottom;
                }
                else
                {
                    w.FromPort = DiagramPortSide.Bottom;
                    w.ToPort = DiagramPortSide.Top;
                }
            }
            else if (dx >= -20.0 || dy > 80.0)
            {
                // Standard left-to-right RF path AND forward multi-row wrap (exits Right of row end -> enters Left of next row start)
                w.FromPort = DiagramPortSide.Right;
                w.ToPort = DiagramPortSide.Left;
            }
            else
            {
                // True same-row / upward feedback loop
                w.FromPort = DiagramPortSide.Left;
                w.ToPort = DiagramPortSide.Right;
            }
        }

        RefitExplicitGroups(doc);
    }

    /// <summary>
    /// Ensures explicit editable DiagramGroupBox containers exist for any node.Group labels,
    /// and refits populated boxes snugly around their member nodes while preserving empty user boxes.
    /// </summary>
    public static void RefitExplicitGroups(CustomDiagramDocument doc)
    {
        var existingByTitle = doc.Groups
            .Where(g => g != null)
            .GroupBy(g => (g.Title ?? "").Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        int nextG = doc.Groups.Count + 1;
        string NextGroupId()
        {
            while (doc.Groups.Any(g => g.Id == $"g{nextG}")) nextG++;
            return $"g{nextG++}";
        }

        string PickDefaultColor(string title)
        {
            if (title.Contains("功放") || title.Contains("功率放大") || title.Contains("发射") || title.Contains("Power Amp", StringComparison.OrdinalIgnoreCase) || title.Contains("PA", StringComparison.OrdinalIgnoreCase) || title.Contains("Transmit", StringComparison.OrdinalIgnoreCase)) return "rose";
            if (title.Contains("电源") || title.Contains("供电") || title.Contains("DC", StringComparison.OrdinalIgnoreCase) || title.Contains("LDO", StringComparison.OrdinalIgnoreCase) || title.Contains("Power", StringComparison.OrdinalIgnoreCase)) return "red";
            if (title.Contains("控制") || title.Contains("MCU", StringComparison.OrdinalIgnoreCase) || title.Contains("FPGA", StringComparison.OrdinalIgnoreCase) || title.Contains("数字") || title.Contains("通信") || title.Contains("Control", StringComparison.OrdinalIgnoreCase) || title.Contains("Digital", StringComparison.OrdinalIgnoreCase)) return "teal";
            if (title.Contains("频综") || title.Contains("PLL", StringComparison.OrdinalIgnoreCase) || title.Contains("时钟") || title.Contains("Synth", StringComparison.OrdinalIgnoreCase) || title.Contains("Clock", StringComparison.OrdinalIgnoreCase)) return "indigo";
            if (title.Contains("监测") || title.Contains("检测") || title.Contains("保护") || title.Contains("Monitor", StringComparison.OrdinalIgnoreCase) || title.Contains("Protect", StringComparison.OrdinalIgnoreCase)) return "emerald";
            if (title.Contains("射频") || title.Contains("前端") || title.Contains("RF", StringComparison.OrdinalIgnoreCase) || title.Contains("Front-End", StringComparison.OrdinalIgnoreCase)) return "blue";
            if (title.Contains("变频") || title.Contains("本振") || title.Contains("LO", StringComparison.OrdinalIgnoreCase) || title.Contains("Conversion", StringComparison.OrdinalIgnoreCase) || title.Contains("Mixer", StringComparison.OrdinalIgnoreCase)) return "violet";
            if (title.Contains("中频") || title.Contains("IF", StringComparison.OrdinalIgnoreCase)) return "green";
            if (title.Contains("增益") || title.Contains("衰减") || title.Contains("Gain", StringComparison.OrdinalIgnoreCase) || title.Contains("Atten", StringComparison.OrdinalIgnoreCase)) return "amber";
            return "slate";
        }

        foreach (var grp in doc.Nodes.Where(n => n != null && !string.IsNullOrWhiteSpace(n.Group)).GroupBy(n => n.Group.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            double gx1 = grp.Min(n => n.X) - 20.0;
            double gy1 = grp.Min(n => n.Y) - 32.0;
            double gx2 = grp.Max(n => n.X + n.Width) + 20.0;
            double gy2 = grp.Max(n => n.Y + n.Height) + 18.0;

            if (existingByTitle.TryGetValue(grp.Key, out var box))
            {
                if (!box.AutoFit) continue;
                box.X = Math.Round(gx1);
                box.Y = Math.Round(gy1);
                box.Width = Math.Round(Math.Max(gx2 - gx1, 140.0));
                box.Height = Math.Round(Math.Max(gy2 - gy1, 108.0));
            }
            else
            {
                var created = new DiagramGroupBox
                {
                    Id = NextGroupId(),
                    Title = grp.Key,
                    X = Math.Round(gx1),
                    Y = Math.Round(gy1),
                    Width = Math.Round(Math.Max(gx2 - gx1, 140.0)),
                    Height = Math.Round(Math.Max(gy2 - gy1, 108.0)),
                    ColorKey = PickDefaultColor(grp.Key)
                };
                doc.Groups.Add(created);
                existingByTitle[grp.Key] = created;
            }
        }
    }

    /// <summary>Materializes explicit DiagramGroupBox objects from legacy node.Group labels once if Groups is empty.</summary>
    public static void EnsureExplicitGroups(CustomDiagramDocument doc)
    {
        if (doc.Groups.Count == 0 && doc.Nodes.Any(n => !string.IsNullOrWhiteSpace(n.Group)))
            RefitExplicitGroups(doc);
    }

    /// <summary>Resizes a single group box snugly around all nodes whose centers lie inside it (or share its title).</summary>
    public static bool FitGroupBoxToContents(CustomDiagramDocument doc, DiagramGroupBox box)
    {
        var members = doc.Nodes.Where(n =>
        {
            double cx = n.X + n.Width * 0.5;
            double cy = n.Y + n.Height * 0.5;
            bool inside = cx >= box.X && cx <= box.X + box.Width && cy >= box.Y && cy <= box.Y + box.Height;
            bool named = !string.IsNullOrWhiteSpace(box.Title)
                && string.Equals(n.Group?.Trim(), box.Title.Trim(), StringComparison.OrdinalIgnoreCase);
            return inside || named;
        }).ToList();
        if (members.Count == 0) return false;
        foreach (var m in members)
            if (!string.IsNullOrWhiteSpace(box.Title))
                m.Group = box.Title.Trim();
        box.X = Math.Round(members.Min(n => n.X) - 20.0);
        box.Y = Math.Round(members.Min(n => n.Y) - 32.0);
        box.Width = Math.Round(Math.Max(members.Max(n => n.X + n.Width) + 20.0 - box.X, 140.0));
        box.Height = Math.Round(Math.Max(members.Max(n => n.Y + n.Height) + 18.0 - box.Y, 108.0));
        return true;
    }

    /// <summary>
    /// Live-refits all group boxes with AutoFit=true around their member nodes (nodes matching box.Title).
    /// Empty boxes retain their existing geometry so newly created containers remain visible.
    /// </summary>
    public static void RefitAutoFitGroups(CustomDiagramDocument doc)
    {
        if (doc.Groups.Count == 0) return;
        foreach (var box in doc.Groups)
        {
            if (!box.AutoFit || string.IsNullOrWhiteSpace(box.Title)) continue;
            string title = box.Title.Trim();
            var members = doc.Nodes
                .Where(n => string.Equals(n.Group?.Trim(), title, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (members.Count == 0) continue;
            double gx1 = Math.Round(members.Min(n => n.X) - 20.0);
            double gy1 = Math.Round(members.Min(n => n.Y) - 32.0);
            double gx2 = Math.Round(members.Max(n => n.X + n.Width) + 20.0);
            double gy2 = Math.Round(members.Max(n => n.Y + n.Height) + 18.0);
            box.X = gx1;
            box.Y = gy1;
            box.Width = Math.Max(gx2 - gx1, 140.0);
            box.Height = Math.Max(gy2 - gy1, 108.0);
        }
    }

    public static void AlignHorizontalCenter(CustomDiagramDocument doc, IReadOnlyCollection<string> nodeIds)
    {
        var nodes = doc.Nodes.Where(n => nodeIds.Contains(n.Id)).ToList();
        if (nodes.Count < 2) return;
        double avgCy = nodes.Average(n => n.Y + n.Height * 0.5);
        double targetCy = doc.SnapToGrid ? Snap(avgCy) : Math.Round(avgCy);
        foreach (var n in nodes)
            n.Y = Math.Round(targetCy - n.Height * 0.5);
    }

    public static void AlignVerticalCenter(CustomDiagramDocument doc, IReadOnlyCollection<string> nodeIds)
    {
        var nodes = doc.Nodes.Where(n => nodeIds.Contains(n.Id)).ToList();
        if (nodes.Count < 2) return;
        double avgCx = nodes.Average(n => n.X + n.Width * 0.5);
        double targetCx = doc.SnapToGrid ? Snap(avgCx) : Math.Round(avgCx);
        foreach (var n in nodes)
            n.X = Math.Round(targetCx - n.Width * 0.5);
    }

    public static void DistributeHorizontally(CustomDiagramDocument doc, IReadOnlyCollection<string> nodeIds)
    {
        var nodes = doc.Nodes.Where(n => nodeIds.Contains(n.Id)).OrderBy(n => n.X + n.Width * 0.5).ToList();
        if (nodes.Count < 3) return;
        double firstCx = nodes[0].X + nodes[0].Width * 0.5;
        double lastCx = nodes[^1].X + nodes[^1].Width * 0.5;
        double step = (lastCx - firstCx) / (nodes.Count - 1);
        for (int i = 1; i < nodes.Count - 1; i++)
        {
            double cx = firstCx + i * step;
            double targetCx = doc.SnapToGrid ? Snap(cx) : Math.Round(cx);
            nodes[i].X = Math.Round(targetCx - nodes[i].Width * 0.5);
        }
    }

    public static (double X, double Y) GetPortPoint(DiagramNode n, DiagramPortSide side)
    {
        double x = double.IsFinite(n.X) ? n.X : 0.0;
        double y = double.IsFinite(n.Y) ? n.Y : 0.0;
        double w = double.IsFinite(n.Width) ? Math.Max(n.Width, 0.0) : 0.0;
        double h = double.IsFinite(n.Height) ? Math.Max(n.Height, 0.0) : 0.0;
        return side switch
        {
            DiagramPortSide.Left => (x, y + h * 0.5),
            DiagramPortSide.Right => (x + w, y + h * 0.5),
            DiagramPortSide.Top => (x + w * 0.5, y),
            DiagramPortSide.Bottom => (x + w * 0.5, y + h),
            _ => (x + w, y + h * 0.5)
        };
    }

    /// <summary>Computes crisp right-angle orthogonal polyline points between two ports.</summary>
    public static List<(double X, double Y)> ComputeWirePolyline(DiagramNode from, DiagramPortSide fromPort, DiagramNode to, DiagramPortSide toPort, bool orthogonal)
    {
        var p0 = GetPortPoint(from, fromPort);
        var p1 = GetPortPoint(to, toPort);
        if (!orthogonal)
            return [p0, p1];

        bool fHoriz = fromPort is DiagramPortSide.Left or DiagramPortSide.Right;
        bool tHoriz = toPort is DiagramPortSide.Left or DiagramPortSide.Right;
        const double stub = 26.0;

        (double X, double Y) Offset((double X, double Y) pt, DiagramPortSide side, double d) => side switch
        {
            DiagramPortSide.Left => (pt.X - d, pt.Y),
            DiagramPortSide.Right => (pt.X + d, pt.Y),
            DiagramPortSide.Top => (pt.X, pt.Y - d),
            DiagramPortSide.Bottom => (pt.X, pt.Y + d),
            _ => pt
        };

        // Direct straight line when aligned nicely
        if (fHoriz && tHoriz && Math.Abs(p0.Y - p1.Y) < 1.5 &&
            ((fromPort == DiagramPortSide.Right && toPort == DiagramPortSide.Left && p1.X >= p0.X) ||
             (fromPort == DiagramPortSide.Left && toPort == DiagramPortSide.Right && p0.X >= p1.X)))
        {
            return [p0, p1];
        }
        if (!fHoriz && !tHoriz && Math.Abs(p0.X - p1.X) < 1.5 &&
            ((fromPort == DiagramPortSide.Top && toPort == DiagramPortSide.Bottom && p0.Y >= p1.Y) ||
             (fromPort == DiagramPortSide.Bottom && toPort == DiagramPortSide.Top && p1.Y >= p0.Y)))
        {
            return [p0, p1];
        }

        if (fHoriz && tHoriz)
        {
            bool forward = (fromPort == DiagramPortSide.Right && toPort == DiagramPortSide.Left && p1.X > p0.X + 16)
                        || (fromPort == DiagramPortSide.Left && toPort == DiagramPortSide.Right && p0.X > p1.X + 16);
            if (forward)
            {
                double midX = (p0.X + p1.X) * 0.5;
                return [p0, (midX, p0.Y), (midX, p1.Y), p1];
            }
            var s0 = Offset(p0, fromPort, stub);
            var s1 = Offset(p1, toPort, stub);
            // Forward row-wrap (from row above -> to row below): route cleanly in open horizontal gutter above destination row & below any upper-row LO nodes
            double midY = p1.Y - p0.Y > 80.0
                ? to.Y - 40.0
                : Math.Abs(p0.Y - p1.Y) > 80.0
                    ? (p0.Y + p1.Y) * 0.5
                    : Math.Max(from.Y + from.Height, to.Y + to.Height) + 32.0;
            return [p0, s0, (s0.X, midY), (s1.X, midY), s1, p1];
        }

        if (!fHoriz && !tHoriz)
        {
            bool forward = (fromPort == DiagramPortSide.Bottom && toPort == DiagramPortSide.Top && p1.Y > p0.Y + 16)
                        || (fromPort == DiagramPortSide.Top && toPort == DiagramPortSide.Bottom && p0.Y > p1.Y + 16);
            if (forward)
            {
                double midY = (p0.Y + p1.Y) * 0.5;
                return [p0, (p0.X, midY), (p1.X, midY), p1];
            }
            var s0 = Offset(p0, fromPort, stub);
            var s1 = Offset(p1, toPort, stub);
            double midX = Math.Abs(p0.X - p1.X) > 80.0
                ? (p0.X + p1.X) * 0.5
                : Math.Max(from.X + from.Width, to.X + to.Width) + 32.0;
            return [p0, s0, (midX, s0.Y), (midX, s1.Y), s1, p1];
        }

        // L-shaped perpendicular connection: only use direct 1-corner L-bend when both ports face forward without cutting through a node body
        if (fHoriz && !tHoriz)
        {
            bool fromOk = (fromPort == DiagramPortSide.Right && p1.X >= p0.X + 4.0)
                       || (fromPort == DiagramPortSide.Left && p1.X <= p0.X - 4.0);
            bool toOk = (toPort == DiagramPortSide.Top && p0.Y <= p1.Y - 4.0)
                     || (toPort == DiagramPortSide.Bottom && p0.Y >= p1.Y + 4.0);
            if (fromOk && toOk)
                return [p0, (p1.X, p0.Y), p1];
            var s0 = Offset(p0, fromPort, stub);
            var s1 = Offset(p1, toPort, stub);
            double routeY = s1.Y;
            if (!fromOk && routeY > from.Y - 12.0 && routeY < from.Y + from.Height + 12.0)
                routeY = toPort == DiagramPortSide.Top
                    ? Math.Min(from.Y, to.Y) - 28.0
                    : Math.Max(from.Y + from.Height, to.Y + to.Height) + 28.0;
            double routeX = s0.X;
            if (!toOk && routeX > to.X - 12.0 && routeX < to.X + to.Width + 12.0)
                routeX = fromPort == DiagramPortSide.Right
                    ? Math.Max(from.X + from.Width, to.X + to.Width) + 28.0
                    : Math.Min(from.X, to.X) - 28.0;
            return [p0, (routeX, p0.Y), (routeX, routeY), (p1.X, routeY), p1];
        }
        else
        {
            bool fromOk = (fromPort == DiagramPortSide.Bottom && p1.Y >= p0.Y + 4.0)
                       || (fromPort == DiagramPortSide.Top && p1.Y <= p0.Y - 4.0);
            bool toOk = (toPort == DiagramPortSide.Left && p0.X <= p1.X - 4.0)
                     || (toPort == DiagramPortSide.Right && p0.X >= p1.X + 4.0);
            if (fromOk && toOk)
                return [p0, (p0.X, p1.Y), p1];
            var s0 = Offset(p0, fromPort, stub);
            var s1 = Offset(p1, toPort, stub);
            double routeX = s1.X;
            if (!fromOk && routeX > from.X - 12.0 && routeX < from.X + from.Width + 12.0)
                routeX = toPort == DiagramPortSide.Left
                    ? Math.Min(from.X, to.X) - 28.0
                    : Math.Max(from.X + from.Width, to.X + to.Width) + 28.0;
            double routeY = s0.Y;
            if (!toOk && routeY > to.Y - 12.0 && routeY < to.Y + to.Height + 12.0)
                routeY = fromPort == DiagramPortSide.Bottom
                    ? Math.Max(from.Y + from.Height, to.Y + to.Height) + 28.0
                    : Math.Min(from.Y, to.Y) - 28.0;
            return [p0, (p0.X, routeY), (routeX, routeY), (routeX, p1.Y), p1];
        }
    }
}
