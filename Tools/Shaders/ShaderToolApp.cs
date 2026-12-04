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

    /// <summary>Stages draw above the ECS layer they sit on.</summary>
    private const int StageZ = UiLayers.Base + 1;

    private readonly ShaderStills _stills;
    private readonly ShaderGrid _grid;
    private readonly StackShelf _shelf;

    private readonly ShaderToolLayout _ui;
    private readonly WorkspaceExplorer _explorer;
    private readonly PlanPanels _plan;
    private readonly FooterDocks _footer;
    private float _previewFor = -1;

    /// <summary>The preview's overlays, kept across shaders: the triangles' edges, and where uv is 0 and 1.</summary>
    private bool _showGraph, _showTriangles = StartTriangles, _showUv;

    /// <summary>Whether the TRIANGLES overlay starts on (<c>--triangles</c>).</summary>
    public static bool StartTriangles { get; set; }
    private EffectPreview? _effect;

    private int _picked = -1;
    private int _wanted;
    private ShaderCodeEditor? _code;
    private Handle _codeItem;

    /// <summary>The files as last saved or read, for telling whether the code has changes.</summary>
    private List<StackFile> _disk = [];
    private int _seenVersion = -1;

    private readonly SystemRoot _systems;
    private readonly ToastSystem _toasts;
    private readonly ShaderDocs _docs;
    private readonly IDisposable _presses, _gridPresses;
    private readonly ShaderSearch _search;

    public ShaderToolApp(HostWindowOptions window, string? open, bool graph = false) : base("Xanadu Shaders", window)
    {
        _showGraph = graph;
        _toasts = new ToastSystem(Entities, new Vector2(Width, Height), HostPlatform.Visuals);
        _docs = new ShaderDocs(Entities);
        _systems = new SystemRoot(Entities, "Shaders") { _toasts, _docs.System, new Xanadu.Ui.Systems.Groups.TimelineSystemGroup(Pointer, Pointer), new LookSystem(Entities) };
        UseSystems(_systems);
        _stills = new ShaderStills(Renderer, Canvas, Width, Height);
        _grid = new ShaderGrid(UiNode.Layer(Entities, default, UiLayers.ShaderPicker, null, UiStage.Full).Theme(UiThemes.Tools));
        _shelf = new StackShelf(_grid, _stills);
        _shelf.Load(open);
        _wanted = Math.Max(0, _shelf.Find(open));
        _ui = new ShaderToolLayout(Entities, _showGraph);
        _ui.TrianglesButton.Chosen(_showTriangles);
        _explorer = new WorkspaceExplorer(_ui.ExplorerSlot);
        _plan = new PlanPanels(Entities, _ui.ResourcesSlot, _ui.InspectorSlot);
        _footer = new FooterDocks(Entities, Renderer, Canvas.RootHandle, StageZ + 1, _ui);
        _plan.Watched = name => { _ui.ShowFooter(ToolCommand.Data); _footer.Data.Focus(name); };
        _presses = UiCommandEvents.OnPressed<ToolCommand>(Entities, (command, _, _) => Pressed(command));
        _gridPresses = UiCommandEvents.OnPressed<GridCommand>(Entities, (command, press, _) => GridPressed(command, press.Arg));
        ListenToExplorer();
        _search = new ShaderSearch(new QuickPick(Entities), new SearchPlaces(() => _shelf.Places, StackFiles, () => _picked >= 0 ? _shelf[_picked].Path : null,
            path => _asked.Add(new OpenStack(path)), () => ToolActions.All(Pressed)));
    }

    /// <summary>A stack's files as they are now: its unsaved edits, else the folder's.</summary>
    private IReadOnlyList<StackFile> StackFiles(string path) => _shelf.Unsaved.FirstOrDefault(kept => kept.Key.Path == path).Value ?? ShaderStacks.Store.Read(path);

    protected override void BeforeSystems(float delta) => _docs.ReadKeys(Inputs.Keyboard, TerminalOpen);
    protected override bool BurstFrame() => _code?.Run?.Burst() == true;

    protected override void Tick(float delta, float time)
    {
        var laps = TickLaps.Start();
        _stills.Settle();
        if (!UiLayout.Settled(_ui.CodeSlot) || !UiLayout.Settled(_ui.SideSlot))
            return;
        FitPreview();

        // Under the docs the tool rests: its editor's stand-ins would overwrite the player the docs' editor sets.
        bool docs = _docs.Blocks;
        if (!docs && _wanted == _picked && ShaderGrid.TakeStartOpen())
            _grid.Show(true);
        if (_grid.Open && Inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Escape))
            CloseGrid();
        if (!docs)
            FollowGrid();

        if (_wanted != _picked)
            Pick(_wanted);
        if (_code is null || docs)
            return;

        // The overlays don't draw graphs yet: their buttons rest while one is shown.
        bool graph = _effect?.HasGraph == true;
        UiLayout.SetDisabled(_ui.TrianglesButton, graph);
        UiLayout.SetDisabled(_ui.UvButton, graph);

        laps.Lap("shader tool: stills, grid, bar");
        _code.Update(delta, time, Inputs);
        _search.Update(_code, Inputs, delta);
        if (PlanPanels.TakeStartOpen())
            _ui.ShowLeft(ToolCommand.Resources);
        _plan.Show(_code, _footer.Perf);
        _footer.Update(_code, _ui, time);
        RunStrip.Show(_code, _ui, Seconds, _footer.Perf);
        _ui.ShowView(_code.ShowsGraph ? ShaderViewMode.Graph : _code.ShowsSpirv ? ShaderViewMode.Spirv : ShaderViewMode.Code);
        ShowChanges();
        _explorer.Show(_shelf.Places, _shelf[_picked].Path, _code.FileLooks, _code.OpenFileName,
            _shelf.Unsaved.Keys.Select(file => file.Path).ToHashSet(), _shelf.Looks);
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

    private void Pressed(ToolCommand command)
    {
        if (_code is null)
            return;
        switch (command)
        {
            case ToolCommand.Explorer or ToolCommand.Resources: _ui.ShowLeft(command); break;
            case ToolCommand.Data or ToolCommand.Perf or ToolCommand.Output: _ui.ShowFooter(command, toggle: true); break;
            case ToolCommand.Browse: _grid.Show(true); return;
            case ToolCommand.Code: _showGraph = false; _code.ShowCode(); _ui.ShowView(ShaderViewMode.Code); break;
            case ToolCommand.Graph: _showGraph = true; _code.ShowsGraph = true; _ui.ShowView(ShaderViewMode.Graph); break;
            case ToolCommand.Spirv: _showGraph = false; _code.ShowSpirv(); _ui.ShowView(_code.ShowsSpirv ? ShaderViewMode.Spirv : ShaderViewMode.Code); break;
            case ToolCommand.Triangles: Flip(ref _showTriangles, _ui.TrianglesButton); break;
            case ToolCommand.Uv: Flip(ref _showUv, _ui.UvButton); break;
            case ToolCommand.Docs: _docs.System.Toggle(); break;
            case ToolCommand.Inspect: _ui.InspectButton.Chosen(_code.Inspector.Flip()); break;
            case ToolCommand.Fixture: _code.Fixtures.Next(); break;
            case ToolCommand.Save: Save(); break;
            case ToolCommand.Revert: Revert(); break;
            case ToolCommand.Pause or ToolCommand.Step or ToolCommand.RunFast or ToolCommand.Reset or ToolCommand.NodeBack or ToolCommand.NodeOn: RunStrip.Press(command, _code); break;
        }
        _code?.Focus();
    }

    /// <summary>Flips an overlay: bright blue while it shows (the buttons at rest are muted).</summary>
    private bool Flip(ref bool on, UiNode button)
    {
        on = !on;
        button.Chosen(on);
        _effect?.ShowOverlays(_showTriangles, _showUv);
        return on;
    }

    /// <summary>Opens a stack: its unsaved files if it has some, else the folder's.</summary>
    private void Pick(int index)
    {
        if (_picked >= 0 && _code is not null)
            Keep();
        _code?.Dispose();
        if (!_codeItem.Equals(default(Handle)))
            CanvasServer.Current.Free(_codeItem);

        _picked = index;
        ShaderFile file = _shelf[index];
        _footer.Perf.SetStack(file.Path);
        _disk = ShaderStacks.Store.Read(file.Path);
        List<StackFile> files = _shelf.Unsaved.GetValueOrDefault(file, _disk);

        _codeItem = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_codeItem, Canvas.RootHandle);
        CanvasServer.Current.SetZIndex(_codeItem, StageZ);
        var slots = new ShaderEditorSlots(_ui.CodeSlot, _ui.BarSlot, _ui.Preview, _ui.SideSlot, _ui.DividerSlot, Column: false);
        _effect = null;
        _code = new ShaderCodeEditor(Entities, _codeItem, slots, file.Path, files,
            item =>
            {
                _effect = new EffectPreview(Renderer, item, file.Path);
                _effect.ShowOverlays(_showTriangles, _showUv);
                return _effect;
            });
        _code.SaveRequested += Save;
        _code.Toasts = _toasts;
        _code.ShowsGraph = _showGraph;
        _seenVersion = -1;

        _ui.ShowStack(file.Name);
        _grid.Mark(index);
    }

    /// <summary>Remembers the open stack's files while another is picked, if they differ from the folder.</summary>
    private void Keep()
    {
        ShaderFile file = _shelf[_picked];
        List<StackFile> files = _code!.Files;
        if (files.SequenceEqual(_disk))
            _shelf.Unsaved.Remove(file);
        else
            _shelf.Unsaved[file] = files;
    }

    private void Save()
    {
        if (_code is null)
            return;

        ShaderFile file = _shelf[_picked];
        List<StackFile> files = _code.Files;
        if (ShaderStacks.Store.Write(file.Path, files) is { } error)
        {
            _ui.ShowRefusal("not saved: " + error);
            return;
        }

        _disk = files;
        _shelf.Unsaved.Remove(file);
        _seenVersion = -1;
        // The thumbnail draws the file, so it compiles again from what was just written.
        _shelf.Saved(_picked, Renderer);
    }

    /// <summary>Puts the folder's files back: a fresh editor on them.</summary>
    private void Revert()
    {
        _shelf.Unsaved.Remove(_shelf[_picked]);
        Reopen(_picked);
    }

    /// <summary>Opens a stack again next frame, its editor made afresh.</summary>
    private void Reopen(int index)
    {
        _code?.Dispose();
        _code = null;
        (_picked, _wanted) = (-1, index);
    }

    /// <summary>Marks the bar and the grid when the files differ from the folder; checked only when they change.</summary>
    private void ShowChanges()
    {
        if (_code!.Version == _seenVersion)
            return;

        _seenVersion = _code.Version;
        List<StackFile> files = _code.Files;
        bool changed = !files.SequenceEqual(_disk);
        if (changed)
            _shelf.Unsaved[_shelf[_picked]] = files;
        else
            _shelf.Unsaved.Remove(_shelf[_picked]);

        _ui.ShowSaved(changed);
        UiLayout.SetDisabled(_ui.Save, !changed);
        UiLayout.SetDisabled(_ui.Revert, !changed);
        _shelf.Name(_shelf.Unsaved.ContainsKey);
    }

    #region Explorer and grid

    /// <summary>The explorer's and the grid's wishes, heard while the UI's systems run and acted on in the tick.</summary>
    private readonly List<object> _asked = [];

    private void ListenToExplorer()
    {
        Entity explorer = _explorer.Entity;
        void Hear<T>() where T : struct => explorer.AddSignalHandler<T>(signal => _asked.Add(signal.Event!));
        Hear<OpenStack>(); Hear<OpenStackFile>(); Hear<MakeStack>(); Hear<MakeFolder>(); Hear<RenamePlace>();
        Hear<MovePlace>(); Hear<DeletePlace>(); Hear<MakeStackFile>(); Hear<RenameStackFile>(); Hear<RemoveStackFile>();
    }

    private void GridPressed(GridCommand command, int card) => _asked.Add((command, card));

    /// <summary>Does what was asked since the last tick, the disk first; a refusal is said on the bar.</summary>
    private void FollowGrid()
    {
        if (_grid.TakeMenuPick() is { } pick)
        {
            if (pick.Item == ShaderGrid.Rename)
                _grid.BeginRename(pick.File, _shelf[pick.File]);
            else
                _asked.Add(new DeletePlace(_shelf[pick.File].Path));
        }

        if (_grid.Renamed() is { } renamed)
            _asked.Add(new RenamePlace(_shelf[renamed.File].Path, renamed.Typed));

        List<object> asked = [.. _asked];
        _asked.Clear();
        foreach (object wish in asked)
        {
            switch (wish)
            {
                case OpenStack open when _shelf.Find(open.Path) is >= 0 and int index: _wanted = index; break;
                case OpenStackFile file: _code?.ShowFile(file.Name); break;
                case MakeStack make: Made(_shelf.Make(make.Folder)); break;
                case MakeFolder make: Said(_shelf.MakeFolder(make.Folder)); break;
                case RenamePlace rename: Move(rename.Path, $"{ShaderStacks.FolderOf(rename.Path)}/{rename.Name}"); break;
                case MovePlace move: Move(move.Path, $"{move.Into}/{ShaderStacks.NameOf(move.Path)}"); break;
                case DeletePlace delete: Delete(delete.Path); break;
                case MakeStackFile: _code?.AskNewFile(); break;
                case RenameStackFile file: _code?.RenameStackFile(file.Name, file.To); break;
                case RemoveStackFile file: _code?.AskRemoveFile(file.Name); break;
                case (GridCommand.Pick, int card): _wanted = card; CloseGrid(); break;
                case (GridCommand.New, int): Made(_shelf.Make(ShaderStacks.Store.Root)); CloseGrid(); break;
                case (GridCommand.Close, int): CloseGrid(); break;
            }
        }
    }

    private void CloseGrid()
    {
        _grid.Show(false);
        _code?.Focus();
    }

    private void Made((int Index, string? Error) made)
    {
        if (!Said(made.Error))
            _wanted = made.Index;
    }

    /// <summary>Says the disk's refusal on the bar; true when there was one.</summary>
    private bool Said(string? error)
    {
        if (error is not null)
            _ui.ShowRefusal("not done: " + error);
        return error is not null;
    }

    /// <summary>Moves a stack or a folder, its stacks keeping their unsaved edits; the open one opens again at its new path.</summary>
    private void Move(string from, string to)
    {
        if (from == to)
            return;
        if (_picked >= 0 && _code is not null)
            Keep();
        (List<int> moved, string? error) = _shelf.Move(from, to);
        if (!Said(error) && moved.Contains(_picked))
            Reopen(_picked);
    }

    private void Delete(string path)
    {
        (List<int> gone, string? error) = _shelf.Delete(path);
        if (!Said(error) && gone.Contains(_picked))
            Reopen(_shelf.First());
    }

    #endregion

    protected override void RenderOffscreen(MoonWorks.Graphics.CommandBuffer commands) => _code?.Render(commands);

    protected override void Shutdown()
    {
        _code?.Dispose();
        _presses.Dispose();
        _gridPresses.Dispose();
        _explorer.Dispose();
        _plan.Dispose();
        _footer.Dispose();
        _docs.System.Dispose();
    }
}
