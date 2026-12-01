using System.Collections.Generic;
using System.Globalization;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Ui.Ecs.Ui.Tree.UiSpecs;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>
/// The F3 frame breakdown: every part of the frame the host times, as a
/// <see cref="UiTree"/> with its milliseconds per frame over the live and
/// average windows the system tree uses. Parts can appear while running
/// (an exe's tick names its own): the items are built again then.
/// </summary>
public sealed partial class DebugPressedOverlaySystem
{
    private const float PhaseCellWidth = 80;
    private static readonly float[] PhaseCellWidths = [PhaseCellWidth, PhaseCellWidth];

    /// <summary>A part at or above this share of the frame is coloured as a warning.</summary>
    private const float HeavyShare = 0.25f;

    private sealed class PhaseWindow
    {
        public double[] LiveStart = [];
        public double[] AverageStart = [];
        public long LiveFrames;
        public long AverageFrames;
    }

    private readonly PhaseWindow _phaseWindow = new();
    private readonly List<UiTreeItem> _phaseItems = [];
    private string[] _phaseLiveText = [];
    private string[] _phaseAverageText = [];
    private bool[] _phaseHeavy = [];
    private UiNode _phaseTree;
    private float _phaseLiveClock;
    private float _phaseAverageClock;

    private void BuildPhases(UiNode panel)
    {
        if (_phases is null)
            return;

        float labelWidth = TreeWidth - PhaseCellWidth * 2;
        var tree = new Tree(TreeWidth, TreeRowHeight, cellWidths: PhaseCellWidths);
        panel.Add(new Label("WHERE THE FRAME GOES", UiType.Caption, ink: Ink.Accent, width: TreeWidth, height: CaptionHeight));
        panel.Add(new Row(main: Main.Start)
        {
            new Label("part", FontSize, ink: Ink.Dim, width: labelWidth, height: DebugTable.RowHeight),
            new Label("live ms", FontSize, ink: Ink.Dim, align: Align.Right, width: PhaseCellWidth, height: DebugTable.RowHeight),
            new Label("avg ms", FontSize, ink: Ink.Dim, align: Align.Right, width: PhaseCellWidth, height: DebugTable.RowHeight),
        });
        panel.Add(new Column(width: TreeWidth, cross: Cross.Start) { tree });
        _phaseTree = tree.Node;
        BuildPhaseRows();
    }

    /// <summary>A tree item per part as the source lists them now, the windows started again.</summary>
    private void BuildPhaseRows()
    {
        int count = _phases!.Phases.Count;
        _phaseLiveText = new string[count];
        _phaseAverageText = new string[count];
        _phaseHeavy = new bool[count];
        System.Array.Fill(_phaseLiveText, "-");
        System.Array.Fill(_phaseAverageText, "-");

        SyncPhaseTree();

        _phaseWindow.LiveStart = Snapshot();
        _phaseWindow.AverageStart = Snapshot();
        _phaseWindow.LiveFrames = _phaseWindow.AverageFrames = _phases.Frames;
        _phaseLiveClock = _phaseAverageClock = 0;
    }

    private void SyncPhaseTree()
    {
        _phaseItems.Clear();
        var parentAtDepth = new List<string>();
        int count = _phases!.Phases.Count;
        for (int i = 0; i < count; i++)
        {
            FramePhase phase = _phases.Phases[i];
            string id = $"{phase.Depth}:{phase.Name}";
            while (parentAtDepth.Count <= phase.Depth)
                parentAtDepth.Add("");
            parentAtDepth[phase.Depth] = id;
            string? parent = phase.Depth > 0 ? parentAtDepth[phase.Depth - 1] : null;
            Color ink = _phaseHeavy[i] ? UiRole.Warn : phase.Depth == 0 ? UiRole.Accent : UiRole.Text;
            _phaseItems.Add(new UiTreeItem(id, parent, phase.Name, Cells: [_phaseLiveText[i], _phaseAverageText[i]], Tint: ink));
        }

        _phaseTree.SetTreeItems(_phaseItems);

        int index = 0;
        foreach (Entity node in UiTreeControl.Nodes(_phaseTree.Entity))
        {
            if (index >= count)
                break;
            FramePhase phase = _phases.Phases[index];
            Color ink = _phaseHeavy[index] ? UiRole.Warn : phase.Depth == 0 ? UiRole.Accent : UiRole.Text;
            foreach (Entity cell in UiTreeControl.Cells(node))
                UiText.SetColor(cell, ink);
            index++;
        }
    }

    private double[] Snapshot()
    {
        var totals = new double[_phases!.Phases.Count];
        for (int i = 0; i < totals.Length; i++)
            totals[i] = _phases.TotalMs(i);
        return totals;
    }

    private void RefreshPhases(float delta)
    {
        if (_phases is null || _phaseLiveText.Length == 0)
            return;
        if (_phases.Phases.Count != _phaseLiveText.Length)
            BuildPhaseRows();

        _phaseLiveClock += delta;
        _phaseAverageClock += delta;
        bool changed = false;
        if (_phaseLiveClock >= LiveWindow)
        {
            _phaseLiveClock = 0;
            Close(_phaseLiveText, ref _phaseWindow.LiveStart, ref _phaseWindow.LiveFrames, colour: false);
            changed = true;
        }

        if (_phaseAverageClock >= AverageWindow)
        {
            _phaseAverageClock = 0;
            Close(_phaseAverageText, ref _phaseWindow.AverageStart, ref _phaseWindow.AverageFrames, colour: true);
            changed = true;
        }

        if (changed)
            SyncPhaseTree();
    }

    /// <summary>Writes each part's mean per frame since the window opened, then opens the next one.</summary>
    private void Close(string[] cells, ref double[] start, ref long startFrames, bool colour)
    {
        double[] now = Snapshot();
        long frames = _phases!.Frames - startFrames;
        double frameMs = 0;
        for (int i = 0; i < now.Length; i++)
        {
            if (_phases.Phases[i].Depth == 0)
                frameMs += now[i] - start[i];
        }

        for (int i = 0; i < now.Length; i++)
        {
            double ms = frames > 0 ? (now[i] - start[i]) / frames : double.NaN;
            cells[i] = double.IsNaN(ms) ? "-" : ms.ToString("0.00", CultureInfo.InvariantCulture);
            if (colour)
                _phaseHeavy[i] = frameMs > 0 && (now[i] - start[i]) / frameMs >= HeavyShare && _phases.Phases[i].Depth > 0;
        }

        start = now;
        startFrames = _phases.Frames;
    }
}
