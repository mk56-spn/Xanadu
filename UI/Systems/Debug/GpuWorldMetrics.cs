using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Core.Theme.UiMetrics;
using static Xanadu.Ui.Ecs.Ui.Tree.UiSpecs;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>
/// Left panel of F3's GPU tab: stat tile sections (entities, archetypes, draws, caps &amp; memory, plan resources),
/// live GPU pass timing tree, Doll 1 step tree, and any legacy materials still waiting for a Spine look.
/// Matches the ECS tab's left panel stylistically.
/// </summary>
internal sealed class GpuWorldMetrics
{
    private const int FontSize = UiType.Body;
    private const float TreeWidth = 560;
    private const float TileWidth = 104;
    private const float CaptionHeight = UiType.Caption + Space.Xxs;
    private const float TreeRowHeight = DebugTable.RowHeight + Space.Xxs;
    private const float TimingCellWidth = 80;
    private const float WarnShare = 0.75f;
    private static readonly float[] TimingCells = [TimingCellWidth, TimingCellWidth];
    private static readonly float[] StepCells = [72, 56];

    private enum Stat
    {
        Live, Cpu, Gpu, Ids, FreeIds,
        Archetypes, ActiveArchs, EmptyArchs, Components, Tags,
        Opaque, Ordered, Meshes, Drawn, Looks,
        PoolMb, ArenaKb, CmdPeak, ValPeakMb, WorldMb,
        Steps, Inboxes, Outboxes, Buffers, Surfaces,
        Count,
    }

    private static readonly (string Title, (Stat Stat, string Label)[] Tiles)[] Sections =
    [
        ("ENTITIES", [(Stat.Live, "live"), (Stat.Cpu, "cpu"), (Stat.Gpu, "gpu"), (Stat.Ids, "ids"), (Stat.FreeIds, "free ids")]),
        ("ARCHETYPES & KINDS", [(Stat.Archetypes, "archetypes"), (Stat.ActiveArchs, "active"), (Stat.EmptyArchs, "empty"), (Stat.Components, "components"), (Stat.Tags, "tags")]),
        ("DRAWS & PASSES", [(Stat.Opaque, "opaque"), (Stat.Ordered, "ordered"), (Stat.Meshes, "meshes"), (Stat.Drawn, "drawn"), (Stat.Looks, "looks / pairs")]),
        ("CAPS & MEMORY", [(Stat.PoolMb, "pool MB"), (Stat.ArenaKb, "arena KB"), (Stat.CmdPeak, "cmd peak"), (Stat.ValPeakMb, "val peak MB"), (Stat.WorldMb, "world MB")]),
        ("PLAN & RESOURCES", [(Stat.Steps, "steps"), (Stat.Inboxes, "inboxes"), (Stat.Outboxes, "outboxes"), (Stat.Buffers, "buffers"), (Stat.Surfaces, "surfaces")]),
    ];

    private readonly Entity[] _stats = new Entity[(int)Stat.Count];
    private readonly List<UiTreeItem> _timingItems = [];
    private readonly List<UiTreeItem> _stepItems = [];
    private UiNode _timingTree;
    private UiNode _stepTree;
    private UiNode _waitingSection;
    private Entity _waitingBody;
    private Entity _problemLine;
    private string? _waitingText;
    private bool _stepsBuilt;

    public UiSpec Spec(float panelHeight)
    {
        var body = new Column(gap: Space.Sm, cross: Cross.Start);
        var panel = new Column(
            gap: Space.Sm,
            pad: Space.Sm,
            cross: Cross.Start,
            height: panelHeight,
            tone: Tone.Solid,
            style: n => n.Border(UiRole.Edge).Input())
        {
            new Label("F3 GPU ECS DEBUG", UiType.Section, ink: Ink.Accent),
            new Scroll(width: TreeWidth, grow: 1) { body },
        };

        return new Custom(parent =>
        {
            parent.Add(panel);
            BuildBody(body.Node);
            return panel.Node;
        });
    }

    private void BuildBody(UiNode body)
    {
        var problem = new Label("", FontSize, fit: true, width: TreeWidth);
        body.Add(problem);
        _problemLine = problem.Node.Entity;
        UiText.SetColor(_problemLine, UiRole.Warn);
        UiLayout.SetHidden(_problemLine, true);

        foreach ((string title, (Stat Stat, string Label)[] tiles) in Sections)
        {
            var row = new Row(gap: Space.Sm, main: Main.Start);
            var built = new List<(Stat Stat, Label Value)>(tiles.Length);
            foreach ((Stat stat, string label) in tiles)
            {
                float width = Math.Max(TileWidth, UiNode.Measure(label, UiType.Caption).X + Space.Sm);
                var value = new Label("-", FontSize, width: width, height: DebugTable.RowHeight);
                built.Add((stat, value));
                row.Add(new Column(cross: Cross.Start)
                {
                    new Label(label, UiType.Caption, ink: Ink.Dim, width: width, height: CaptionHeight),
                    value,
                });
            }

            body.Add(new Column(gap: Space.Xxs, cross: Cross.Start)
            {
                new Label(title, UiType.Caption, ink: Ink.Accent, width: TreeWidth, height: CaptionHeight),
                row,
            });
            foreach ((Stat stat, Label value) in built)
                _stats[(int)stat] = value.Node.Entity;
        }

        // GPU pass timing tree
        float timingLabel = TreeWidth - TimingCellWidth * 2;
        var timingTree = new Tree(TreeWidth, TreeRowHeight, cellWidths: TimingCells);
        body.Add(new Label("SPINE GPU TIMING", UiType.Caption, ink: Ink.Accent, width: TreeWidth, height: CaptionHeight));
        body.Add(new Row(main: Main.Start)
        {
            new Label("pass", FontSize, ink: Ink.Dim, width: timingLabel, height: DebugTable.RowHeight),
            new Label("live ms", FontSize, ink: Ink.Dim, align: Align.Right, width: TimingCellWidth, height: DebugTable.RowHeight),
            new Label("avg ms", FontSize, ink: Ink.Dim, align: Align.Right, width: TimingCellWidth, height: DebugTable.RowHeight),
        });
        body.Add(new Column(width: TreeWidth, cross: Cross.Start) { timingTree });
        _timingTree = timingTree.Node;

        // Doll 1 steps tree
        float stepLabel = TreeWidth - StepCells[0] - StepCells[1];
        var stepTree = new Tree(TreeWidth, TreeRowHeight, cellWidths: StepCells);
        body.Add(new Label("DOLL 1 STEPS", UiType.Caption, ink: Ink.Accent, width: TreeWidth, height: CaptionHeight));
        body.Add(new Row(main: Main.Start)
        {
            new Label("step", FontSize, ink: Ink.Dim, width: stepLabel, height: DebugTable.RowHeight),
            new Label("mode", FontSize, ink: Ink.Dim, align: Align.Right, width: StepCells[0], height: DebugTable.RowHeight),
            new Label("rounds", FontSize, ink: Ink.Dim, align: Align.Right, width: StepCells[1], height: DebugTable.RowHeight),
        });
        body.Add(new Column(width: TreeWidth, cross: Cross.Start) { stepTree });
        _stepTree = stepTree.Node;

        // Waiting looks section (hidden when empty)
        var waitingLabel = new Label("", UiType.Caption, ink: Ink.Dim, fit: true, width: TreeWidth);
        var waitingCol = new Column(gap: Space.Xxs, cross: Cross.Start)
        {
            new Label("WAITING FOR A LOOK", UiType.Caption, ink: Ink.Accent, width: TreeWidth, height: CaptionHeight),
            waitingLabel,
        };
        body.Add(waitingCol);
        _waitingSection = waitingCol.Node;
        _waitingBody = waitingLabel.Node.Entity;
        UiLayout.SetHidden(_waitingSection, true);

        _stepsBuilt = false;
        _waitingText = null;
    }

    public void Refresh(IGpuWorldView view, GpuWorldSnapshot? snap, GpuArchetypeTable table)
    {
        bool hasProblem = !string.IsNullOrEmpty(view.Problem);
        UiLayout.SetHidden(_problemLine, !hasProblem);
        if (hasProblem)
            SetLine(_problemLine, "boot failed: " + view.Problem);

        if (snap is not null)
        {
            uint gpuOnly = snap.Live > snap.CpuEntities ? snap.Live - snap.CpuEntities : 0u;
            Set(Stat.Live, U(snap.Live));
            Set(Stat.Cpu, U(snap.CpuEntities));
            Set(Stat.Gpu, U(gpuOnly));
            Set(Stat.Ids, $"{snap.SequenceId}/{ShortCount(snap.MaxIds)}", Share(snap.SequenceId, snap.MaxIds));
            Set(Stat.FreeIds, U(snap.FreeIds));

            Set(Stat.Archetypes, $"{snap.ArchetypeCount}/{snap.MaxArchetypes}", Share(snap.ArchetypeCount, snap.MaxArchetypes));
            Set(Stat.ActiveArchs, table.ActiveCount.ToString(CultureInfo.InvariantCulture));
            Set(Stat.EmptyArchs, table.InactiveCount.ToString(CultureInfo.InvariantCulture));
            Set(Stat.Components, snap.ComponentCount.ToString(CultureInfo.InvariantCulture));
            Set(Stat.Tags, snap.TagCount.ToString(CultureInfo.InvariantCulture));

            Set(Stat.Opaque, U(snap.OpaqueQuads));
            Set(Stat.Ordered, U(snap.OrderedQuads));
            Set(Stat.Meshes, U(snap.MeshDraws));
            Set(Stat.Drawn, U(snap.DrawnQuads));
            Set(Stat.Looks, $"{snap.LookCount} / {snap.PairCount}");

            Set(Stat.PoolMb, $"{Mb(snap.PoolCursor)}/{Mb(snap.PoolCap)}", Share(snap.PoolCursor, snap.PoolCap));
            Set(Stat.ArenaKb, $"{Kb(snap.FrameArenaUsed)}/{Kb(snap.FrameArenaCap)}", Share(snap.FrameArenaUsed, snap.FrameArenaCap));
            Set(Stat.CmdPeak, $"{ShortCount(snap.CommandPeak)}/{ShortCount(snap.CommandCap)}", Share(snap.CommandPeak, snap.CommandCap));
            Set(Stat.ValPeakMb, $"{Mb(snap.ValuePeak)}/{Mb(snap.ValueCap)}", Share(snap.ValuePeak, snap.ValueCap));
            Set(Stat.WorldMb, Mb(snap.WorldBufferBytes + snap.PoolBufferBytes));

            Set(Stat.Steps, snap.FusedRuns.Count > 0 ? $"{snap.Steps.Count} ({snap.FusedRuns.Count}f)" : snap.Steps.Count.ToString(CultureInfo.InvariantCulture));
            Set(Stat.Inboxes, snap.InboxCount.ToString(CultureInfo.InvariantCulture));
            Set(Stat.Outboxes, snap.OutboxCount.ToString(CultureInfo.InvariantCulture));
            Set(Stat.Buffers, snap.PoolBufferBytes > 0 ? $"{snap.BufferCount} ({Mb(snap.PoolBufferBytes)}M)" : snap.BufferCount.ToString(CultureInfo.InvariantCulture));
            Set(Stat.Surfaces, snap.SurfacePoolCount.ToString(CultureInfo.InvariantCulture));

            if (!_stepsBuilt)
                BuildSteps(snap);
        }

        RefreshTimings(view.Timings);
        RefreshWaiting(view.WaitingLooks);
    }

    /// <summary>Makes the step tree be built again from the next snapshot (another plan or world).</summary>
    public void ResetSteps() => _stepsBuilt = false;

    private void BuildSteps(GpuWorldSnapshot snap)
    {
        _stepsBuilt = true;
        _stepItems.Clear();
        var collapsed = new List<string>();
        int f = 0;
        for (int i = 0; i < snap.Steps.Count; i++)
        {
            if (f < snap.FusedRuns.Count && snap.FusedRuns[f].Start == i)
            {
                GpuFusedInfo run = snap.FusedRuns[f];
                string runId = $"f:{run.Index}";
                _stepItems.Add(new UiTreeItem(runId, null, run.Name, Cells: ["fused", $"{run.Count}×"], Tint: UiRole.Accent));
                collapsed.Add(runId);
                for (int k = run.Start; k < run.Start + run.Count && k < snap.Steps.Count; k++)
                {
                    GpuStepInfo s = snap.Steps[k];
                    _stepItems.Add(new UiTreeItem($"s:{s.Index}", runId, s.Name, Cells: [StepMode(s), s.Rounds.ToString(CultureInfo.InvariantCulture)], Tint: UiRole.Text));
                }
                i += run.Count - 1;
                f++;
                continue;
            }
            GpuStepInfo step = snap.Steps[i];
            _stepItems.Add(new UiTreeItem($"s:{step.Index}", null, step.Name, Cells: [StepMode(step), step.Rounds.ToString(CultureInfo.InvariantCulture)], Tint: UiRole.Text));
        }
        _stepTree.SetTreeItems(_stepItems);
        foreach (string id in collapsed)
            UiTreeControl.SetExpanded(_stepTree.Entity, id, false);
    }

    private void RefreshTimings(IReadOnlyList<GpuTimingRow> timings)
    {
        if (timings.Count == 0)
            return;
        _timingItems.Clear();
        var parentAtDepth = new List<string>();
        for (int i = 0; i < timings.Count; i++)
        {
            GpuTimingRow row = timings[i];
            string id = $"{row.Depth}:{i}:{row.Name}";
            while (parentAtDepth.Count <= row.Depth)
                parentAtDepth.Add("");
            parentAtDepth[row.Depth] = id;
            string? parent = row.Depth > 0 ? parentAtDepth[row.Depth - 1] : null;
            Color ink = row.Heavy ? UiRole.Warn : row.Depth == 0 ? UiRole.Accent : UiRole.Text;
            _timingItems.Add(new UiTreeItem(id, parent, row.Name, Cells: [Ms(row.LiveMs), Ms(row.AvgMs)], Tint: ink));
        }
        _timingTree.SetTreeItems(_timingItems);

        int idx = 0;
        foreach (Entity node in UiTreeControl.Nodes(_timingTree.Entity))
        {
            if (idx >= timings.Count)
                break;
            GpuTimingRow row = timings[idx++];
            Color ink = row.Heavy ? UiRole.Warn : row.Depth == 0 ? UiRole.Accent : UiRole.Text;
            foreach (Entity cell in UiTreeControl.Cells(node))
                UiText.SetColor(cell, ink);
        }
    }

    private void RefreshWaiting(IReadOnlyDictionary<string, int> waiting)
    {
        string text = waiting.Count == 0
            ? ""
            : string.Join(", ", waiting.OrderByDescending(w => w.Value).Select(w => $"{w.Key} ×{w.Value}"));
        if (text == _waitingText)
            return;
        _waitingText = text;
        UiLayout.SetHidden(_waitingSection, text.Length == 0);
        if (text.Length > 0)
            UiText.Set(_waitingBody, text);
    }

    private void Set(Stat stat, string text, float share = 0f)
    {
        Entity entity = _stats[(int)stat];
        SetLine(entity, text);
        UiText.SetColor(entity, share >= WarnShare ? UiRole.Warn : UiRole.Text);
    }

    private static void SetLine(Entity line, string text)
    {
        if (line.GetComponent<Text>().Value == text)
            return;
        UiText.Set(line, text);
        Vector2 size = UiNode.Measure(text, FontSize);
        if (size.X <= line.GetComponent<Rectangle>().Bounds.Size.X)
            return;
        line.GetComponent<Rectangle>().Bounds = new Rect2(-size / 2, size);
        line.Parent.AddTag<LayoutDirty>();
    }

    private static string StepMode(GpuStepInfo s) => s.Records ? (s.Indirect ? "ind+rec" : "dir+rec") : (s.Indirect ? "indirect" : "direct");
    private static string U(uint v) => v.ToString(CultureInfo.InvariantCulture);
    private static string Ms(float v) => float.IsNaN(v) ? "-" : v.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Mb(long bytes) => (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);
    private static string Kb(long bytes) => (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture);
    private static float Share(long used, long cap) => cap > 0 ? (float)used / cap : 0f;
    private static string ShortCount(long v) => v >= 1024 ? $"{v / 1024}k" : v.ToString(CultureInfo.InvariantCulture);
}
