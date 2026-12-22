using System;
using System.Collections.Generic;
using System.Globalization;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Diagnostics;
using Xanadu.Core.Storage;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems.Input;
using static Xanadu.Core.Theme.UiMetrics;
using static Xanadu.Ui.Ecs.Ui.Tree.UiSpecs;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>
/// F3's GPU tab, the one it opens on: ECS UI matching the ECS tab stylistically — left scrollable metrics, GPU timings,
/// and Doll 1 step tree (<see cref="GpuWorldMetrics"/>), right archetype table (<see cref="GpuArchetypeTable"/>)
/// with deltas, sorting, paging, dump, and full selected archetype detail with sampled GPU entity IDs. Where no GPU world is running it says so instead.
/// </summary>
internal sealed class GpuWorldPane(IGpuWorldView? view, IOverlayPageSource? paging)
{
    private const int FontSize = UiType.Body;
    private const float ComponentsWidth = 400;
    private const float TagsWidth = 280;
    private const float DetailWidth = 900;
    private const string DumpPath = "gpu-archetypes.txt";
    private static readonly Color Unselected = new(0, 0, 0, 0);

    private readonly GpuWorldMetrics _metrics = new();
    private readonly GpuArchetypeTable _archetypes = new();

    private Entity _root, _running, _idle;
    private DebugTable _table = null!;
    private Entity _archetypeTitle;
    private Entity _pageLine;
    private UiNode _detail;
    private GpuArchetypeRow? _detailFor;
    private string? _lastIdsText;
    private int _epoch = -1;
    private float _refreshClock;
    private bool _pageUpHeld, _pageDownHeld, _selectUpHeld, _selectDownHeld, _sortHeld, _dumpHeld;

    /// <summary>Whether the GPU tab is currently visible: a hidden tab pane is disabled.</summary>
    public bool Shown => !_root.IsNull && _root.Enabled;

    /// <summary>Whether the app has a GPU view at all.</summary>
    public bool Available => view is not null;

    public UiSpec Spec(float panelHeight)
    {
        var archetypesPanel = new Column(
            gap: Space.Sm,
            pad: Space.Sm,
            cross: Cross.Start,
            tone: Tone.Solid,
            style: n => n.Border(UiRole.Edge).Input());

        var row = new Row(gap: Space.Md, cross: Cross.Start)
        {
            _metrics.Spec(panelHeight),
            archetypesPanel,
        };

        var idle = new Column(
            gap: Space.Sm,
            pad: Space.Sm,
            cross: Cross.Start,
            tone: Tone.Solid,
            style: n => n.Border(UiRole.Edge).Input())
        {
            new Label("F3 GPU ECS DEBUG", UiType.Section, ink: Ink.Accent),
            new Label("No GPU world is running here. The ECS tab has the CPU side.", FontSize),
        };
        var pane = new Column(cross: Cross.Start) { idle, row };

        return new Custom(parent =>
        {
            parent.Add(pane);
            _root = pane.Node.Entity;
            _running = row.Node.Entity;
            _idle = idle.Node.Entity;
            ShowRunning();
            BuildArchetypePanel(archetypesPanel.Node);
            _refreshClock = DebugPressedOverlaySystem.LiveWindow;
            return pane.Node;
        });
    }

    private void ShowRunning()
    {
        bool running = view?.World is not null;
        UiLayout.SetHidden(_running, !running);
        UiLayout.SetHidden(_idle, running);
    }

    private void BuildArchetypePanel(UiNode panel)
    {
        var title = new Label("ARCHETYPES -", FontSize, ink: Ink.Accent);
        panel.Add(title);
        _archetypeTitle = title.Node.Entity;
        _table = new DebugTable(
            panel,
            new DebugColumn("#", TextAlign.Right),
            new DebugColumn("n", TextAlign.Right),
            new DebugColumn("Δ", TextAlign.Right),
            new DebugColumn("cap", TextAlign.Right),
            new DebugColumn("use", TextAlign.Right),
            new DebugColumn("KB", TextAlign.Right),
            new DebugColumn("components", TextAlign.Left, ComponentsWidth),
            new DebugColumn("tags", TextAlign.Left, TagsWidth));
        var pageLine = new Label("", FontSize, ink: Ink.Dim);
        var detail = new Column(cross: Cross.Start);
        panel.Add(pageLine);
        panel.Add(detail);
        _pageLine = pageLine.Node.Entity;
        _detail = detail.Node;
        UiLayout.SetHidden(_detail, true);
    }

    public void Update(float delta, long elapsedMs)
    {
        if (view is null)
            return;

        bool shown = Shown;
        view.Showing = shown;
        if (!shown)
            return;

        ShowRunning();
        if (view.World is null)
            return;

        HandleInput();
        view.SelectedArchetype = _archetypes.Selected?.Index ?? -1;
        view.Refresh(delta);

        GpuWorldSnapshot? snap = view.Snapshot;
        if (snap is not null)
        {
            if (snap.Epoch != _epoch)
            {
                _epoch = snap.Epoch;
                _archetypes.Clear();
                _metrics.ResetSteps();
            }
            _archetypes.Refresh(snap.Archetypes, elapsedMs);
        }

        _refreshClock += delta;
        if (_refreshClock >= DebugPressedOverlaySystem.LiveWindow)
        {
            _refreshClock = 0;
            _metrics.Refresh(view, snap, _archetypes);
        }

        RefreshArchetypes(snap);
    }

    private void RefreshArchetypes(GpuWorldSnapshot? snap)
    {
        IReadOnlyList<GpuArchetypeRow> rows = _archetypes.Rows;
        GpuArchetypeRow? selected = _archetypes.Selected;
        int pageCount = _archetypes.PageCount;
        int start = _archetypes.Page * GpuArchetypeTable.PageSize;
        int visible = Math.Clamp(rows.Count - start, 0, GpuArchetypeTable.PageSize);

        string sortLabel = _archetypes.Sort.ToString().ToUpperInvariant();
        SetLine(
            _archetypeTitle,
            $"ARCHETYPES {_archetypes.Count}   ACTIVE {_archetypes.ActiveCount}   INACTIVE {_archetypes.InactiveCount}   SORT: {sortLabel}");

        _table.SetRowCount(visible);
        for (int i = 0; i < visible; i++)
        {
            GpuArchetypeRow row = rows[start + i];
            _table.SetRowFill(i, ReferenceEquals(row, selected) ? UiRole.Selected : Unselected);
            _table.Set(i, 0, row.Index.ToString(CultureInfo.InvariantCulture));
            _table.Set(i, 1, row.Count.ToString(CultureInfo.InvariantCulture));
            _table.Set(i, 2, FormatDelta(row.Delta));
            _table.SetColor(i, 2, row.Growth >= 3 ? UiRole.Warn : UiRole.Text);
            _table.Set(i, 3, row.Capacity.ToString(CultureInfo.InvariantCulture));
            _table.Set(i, 4, $"{row.Used * 100:0}%");
            _table.Set(i, 5, (row.ReservedBytes / 1024f).ToString("0.0", CultureInfo.InvariantCulture));
            _table.Set(i, 6, row.Components);
            _table.Set(i, 7, row.Tags);
        }

        string hint = $"HOME SORT   END DUMP → {DumpPath}";
        SetLine(_pageLine, pageCount > 1
            ? $"PAGE {_archetypes.Page + 1}/{pageCount}   PGUP/PGDN  UP/DOWN  {hint}"
            : $"UP/DOWN SELECT   {hint}");

        RefreshDetail(selected, snap);
    }

    private void RefreshDetail(GpuArchetypeRow? selected, GpuWorldSnapshot? snap)
    {
        UiLayout.SetHidden(_detail, selected is null);
        if (selected is null)
        {
            _detailFor = null;
            _lastIdsText = null;
            return;
        }

        if (!ReferenceEquals(selected, _detailFor))
        {
            _detailFor = selected;
            _lastIdsText = null;
            UiLayout.DeleteChildren(_detail);
            _detail.Text("", FontSize, UiRole.Accent);
            AddWrapped("COMPONENTS " + (selected.ComponentsDetailed.Length > 0 ? selected.ComponentsDetailed : "(none)"));
            AddWrapped("TAGS " + (selected.Tags.Length > 0 ? selected.Tags : "(none)"));
            _detail.Text("", FontSize, UiRole.Text);
        }

        Entity header = _detail.Entity.ChildEntities[0];
        SetLine(header,
            $"ARCHETYPE #{selected.Index}   {selected.Count}/{selected.Capacity} ({selected.Used * 100:0}%)   {selected.RowBytes} B/entity   {selected.ReservedBytes / 1024f:0.0} KB");

        string idsText = snap is not null && snap.SelectedArchetype == selected.Index
            ? (snap.SelectedEntityIds.Length > 0
                ? $"ENTITIES ({snap.SelectedEntityIds.Length} of {selected.Count}) {string.Join(", ", snap.SelectedEntityIds)}"
                : "ENTITIES (empty)")
            : "ENTITIES …";
        if (idsText != _lastIdsText)
        {
            _lastIdsText = idsText;
            SetLine(_detail.Entity.ChildEntities[_detail.Entity.ChildCount - 1], idsText);
        }
    }

    private void AddWrapped(string text)
    {
        foreach (string line in UiTextFit.WrapWords(text, FontSize, DetailWidth))
            _detail.Text(line, FontSize, UiRole.Text);
    }

    private void HandleInput()
    {
        if (paging is null)
            return;

        bool pageUp = paging.PreviousPressed();
        bool pageDown = paging.NextPressed();
        bool selectUp = paging.SelectionUpPressed();
        bool selectDown = paging.SelectionDownPressed();
        bool sort = paging.SortTogglePressed();
        bool dump = paging.DumpPressed();

        if (pageUp && !_pageUpHeld) _archetypes.MovePage(-1);
        if (pageDown && !_pageDownHeld) _archetypes.MovePage(1);
        if (selectUp && !_selectUpHeld) _archetypes.MoveSelection(-1);
        if (selectDown && !_selectDownHeld) _archetypes.MoveSelection(1);
        if (sort && !_sortHeld) _archetypes.CycleSort();
        if (dump && !_dumpHeld) WriteDump();

        _pageUpHeld = pageUp;
        _pageDownHeld = pageDown;
        _selectUpHeld = selectUp;
        _selectDownHeld = selectDown;
        _sortHeld = sort;
        _dumpHeld = dump;
    }

    private void WriteDump()
    {
        string path = GamePaths.Full(DumpPath);
        try
        {
            _archetypes.Dump(path);
            GameLog.Info($"GPU archetypes written to {path}");
        }
        catch (Exception exception)
        {
            GameLog.Warning($"Could not write {path}: {exception.Message}");
        }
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

    private static string FormatDelta(int delta) => delta switch
    {
        > 0 => "+" + delta.ToString(CultureInfo.InvariantCulture),
        < 0 => delta.ToString(CultureInfo.InvariantCulture),
        _ => "0",
    };

    public void Close()
    {
        if (view is not null)
            view.Showing = false;
        _archetypes.Clear();
        _root = _running = _idle = default;
        _detailFor = null;
        _lastIdsText = null;
    }
}
