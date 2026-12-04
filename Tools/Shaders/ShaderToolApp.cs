using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Rendering.Rhythm;
using Xanadu.Core.Theme;
using Xanadu.Host;
using Xanadu.Host.Tools;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Screens.Settings;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>What the tool's own buttons ask.</summary>
internal enum ToolCommand { Explorer, Resources, Data, Perf, Output, Browse, Code, Graph, Spirv, Triangles, Uv, Revert, Save, Pause, Step, RunFast, Reset, NodeBack, NodeOn, Fixture, Inspect, Docs }

/// <summary>
/// The shader IDE: the editor's shell (<see cref="Shell"/>) with the explorer of every folder and stack on the left
/// (<see cref="WorkspaceExplorer"/>), the open stack's code in the centre (<see cref="ShaderCodeEditor"/>) and its
/// preview, values, clips and problems on the right. Every panel edge drags; the preview stays 16:9 in whatever width
/// its panel has. Edits (files added, renamed and removed too) stay in memory, kept per stack while others are
/// picked, until saved (Ctrl+S or SAVE) or put back (REVERT). The strip's BR opens every stack as live
/// thumbnails (<see cref="ShaderGrid"/>). The built-in docs drop over it all on the backtick (<see cref="ShaderDocs"/>).
/// <para>
/// Its parts are systems on the tool's entities (Docs/shader-ide-ecs.md): the stacks (<see cref="ShelfSystem"/>,
/// <see cref="StillSystem"/>), the session editing the open one (<see cref="SessionSystem"/>,
/// <see cref="ChangesSystem"/>) and the buttons (<see cref="ToolbarSystem"/>). The app wires them to the host, which
/// runs the session's editor, preview, compile and chrome itself (<see cref="SessionSystems"/>), as it does the docs'.
/// </para>
/// </summary>
internal sealed class ShaderToolApp : HostApp
{
    // The game's shader globals, filled by the editor's stand-ins; declared before the shipped effects warm.
    static ShaderToolApp()
    {
        RhythmGlobals.Declare();
        Xanadu.Storage.GameFiles.Install();
        PerfDock.EnableNative();
    }

    private readonly ShaderGrid _grid;
    private readonly ShaderToolLayout _ui;
    private readonly WorkspaceExplorer _explorer;
    private readonly PlanPanels _plan;
    private readonly FooterDocks _footer;
    private readonly ShaderDocs _docs;
    private readonly ShelfSystem _shelf;
    private readonly ToolbarSystem _toolbar;
    private readonly ShaderSearch _search;
    private float _previewFor = -1;

    /// <summary>Whether the TRIANGLES overlay starts on (<c>--triangles</c>).</summary>
    public static bool StartTriangles { get; set; }

    public ShaderToolApp(HostWindowOptions window, string? open, bool graph = false) : base("Xanadu Shaders", window)
    {
        var toasts = new ToastSystem(Entities, new Vector2(Width, Height), HostPlatform.Visuals);
        _docs = new ShaderDocs(Entities);
        _grid = new ShaderGrid(UiNode.Layer(Entities, default, UiLayers.ShaderPicker, null, UiStage.Full).Theme(UiThemes.Tools));
        _ui = new ShaderToolLayout(Entities, graph);
        _explorer = new WorkspaceExplorer(_ui.ExplorerSlot);
        _plan = new PlanPanels(Entities, _ui.ResourcesSlot, _ui.InspectorSlot);
        _footer = new FooterDocks(Entities, Renderer, Canvas.RootHandle, SessionSystem.StageZ + 1, _ui);
        _plan.Watched = name => { _ui.ShowFooter(ToolCommand.Data); _footer.Data.Focus(name); };

        var stills = new StillSystem(Renderer, Canvas, Width, Height);
        var session = new SessionSystem(Entities, _ui, Renderer, Canvas.RootHandle, toasts, _footer.Perf, _grid, _explorer.Entity, graph, StartTriangles);
        _shelf = new ShelfSystem(Entities, _grid, stills, _ui, _explorer.Entity, open);
        _toolbar = new ToolbarSystem(Entities, _ui, _grid, _docs);
        UseSystems(new SystemRoot(Entities, "Shaders")
        {
            toasts, _docs.System, new Xanadu.Ui.Systems.Groups.TimelineSystemGroup(Pointer, Pointer), new LookSystem(Entities),
            stills, _toolbar, _shelf, new ChangesSystem(Entities, _ui, _grid, stills, Renderer), session,
        });

        Entity places = Shelf.Places(Entities);
        _search = new ShaderSearch(new QuickPick(Entities), new SearchPlaces(
            () => places.GetComponent<ShaderPlaces>().Value,
            path => Shelf.Stack(Entities, path) is { IsNull: false } stack ? Shelf.FilesOf(stack) : ShaderStacks.Store.Read(path),
            () => Session.Stack(Session.Of(Entities)) is { IsNull: false } stack ? Shelf.PathOf(stack) : null,
            path => places.EmitSignal(new OpenStack(path)),
            () => ToolActions.All(_toolbar.Press)));
    }

    protected override void BeforeSystems(float delta)
    {
        _docs.ReadKeys(Inputs.Keyboard, TerminalOpen);
        Session.Of(Entities).SetTag<Covered>(_docs.Blocks);
    }

    protected override bool BurstFrame() => Session.Code(Entities)?.Run?.Burst() == true;

    /// <summary>After the host ran the sessions: the panels follow the editor (Docs/shader-ide-ecs.md, phase 3 makes these systems).</summary>
    protected override void Tick(float delta, float time)
    {
        var laps = TickLaps.Start();
        if (!UiLayout.Settled(_ui.CodeSlot) || !UiLayout.Settled(_ui.SideSlot))
            return;
        FitPreview();

        Entity session = Session.Of(Entities);
        ShaderCodeEditor? code = session.GetComponent<SessionEditor>().Code;
        bool docs = session.Tags.Has<Covered>();
        if (!docs && code is not null && ShaderGrid.TakeStartOpen())
            _grid.Show(true);
        if (_grid.Open && Inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Escape))
            _shelf.CloseGrid();
        if (code is null || docs)
            return;

        // The overlays don't draw graphs yet: their buttons rest while one is shown.
        bool graph = session.GetComponent<SessionEditor>().Effect?.HasGraph == true;
        UiLayout.SetDisabled(_ui.TrianglesButton, graph);
        UiLayout.SetDisabled(_ui.UvButton, graph);

        laps.Lap("shader tool: bar");
        _search.Update(code, Inputs, delta);
        if (PlanPanels.TakeStartOpen())
            _ui.ShowLeft(ToolCommand.Resources);
        _plan.Show(code, _footer.Perf);
        _footer.Update(code, _ui, time);
        RunStrip.Show(code, _ui, Seconds, _footer.Perf);
        _ui.ShowView(code.ShowsGraph ? ShaderViewMode.Graph : code.ShowsSpirv ? ShaderViewMode.Spirv : ShaderViewMode.Code);
        ShowExplorer(session, code);
    }

    /// <summary>The explorer's tree: every place, the open stack opened out, the stacks with edits and their pictures.</summary>
    private void ShowExplorer(Entity session, ShaderCodeEditor code)
    {
        List<Entity> stacks = Shelf.All(Entities);
        _explorer.Show(Shelf.Places(Entities).GetComponent<ShaderPlaces>().Value, Shelf.PathOf(Session.Stack(session)), code.FileLooks, code.OpenFileName,
            stacks.Where(stack => stack.HasComponent<UnsavedFiles>()).Select(Shelf.PathOf).ToHashSet(),
            stacks.ToDictionary(Shelf.PathOf, ShaderGrid.ThumbOf));
    }

    /// <summary>The preview keeps 16:9 in whatever width its panel was dragged to.</summary>
    private void FitPreview()
    {
        float width = UiLayout.Box(_ui.Shell.RightRegion).Size.X;
        if (width == _previewFor || width <= 0)
            return;
        _previewFor = width;
        _ui.Preview.Height(ShaderToolLayout.PreviewHeight(width));
    }

    protected override void Shutdown()
    {
        Session.Close(Session.Of(Entities));
        _toolbar.Dispose();
        _shelf.Dispose();
        _explorer.Dispose();
        _plan.Dispose();
        _footer.Dispose();
        _docs.System.Dispose();
    }
}
