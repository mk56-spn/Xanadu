using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using MoonWorks.Input;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The tool's buttons (<see cref="ToolCommand"/>), and the action palette doing the same by name (<see cref="Press"/>):
/// heard while the UI runs, done in the update on the session. What they switch (the graph, the overlays) is a tag on
/// the session, so it carries over to the next stack, and the IDE world's look bar shows it from there; saving and
/// reverting are the session's signals. A preview PNG is asked on the session (<see cref="ShotRequested"/>). The game's
/// transport is never done here: the palette's run commands are passed on to the IDE's world (<see cref="IdeWorld.Send"/>),
/// which asks them as its own buttons and keys do. The keys for the PNGs and the compare are read here too.
/// </summary>
internal sealed class ToolbarSystem : BaseSystem, IDisposable
{
    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;
    private readonly ShaderGrid _grid;
    private readonly IDisposable _presses;
    private readonly List<ToolCommand> _pressed = [];
    private readonly MoonWorks.Input.Keyboard _keys;
    private readonly Func<bool> _terminal;
    private readonly IdeWorld _world;
    private int _frames;

    /// <summary>The Manual, which Ctrl+M opens on what the caret is in.</summary>
    public ManualSystem? Manual { get; set; }

    /// <summary>Whether the compare starts on, and swapped (<c>--compare[=swap]</c>).</summary>
    public static (bool On, bool Swapped) StartCompare { get; set; }

    /// <summary>The pixel map that starts on (<c>--undefined</c>, <c>--values</c>, <c>--cost</c>), if any.</summary>
    public static ToolCommand? StartMap { get; set; }

    /// <summary>The preview's size at start (<c>--size=1080|540|270</c>), if not its area's own pixels.</summary>
    public static ToolCommand? StartSize { get; set; }

    /// <summary>A preview PNG asked on that frame of the tool's (<c>--preview-shot</c>): large or not, and where it goes.</summary>
    public static (int Frame, bool Large, string Path)? ShotAt { get; set; }

    public ToolbarSystem(EntityStore store, ShaderToolLayout ui, ShaderGrid grid, MoonWorks.Input.Keyboard keys, Func<bool> terminal, IdeWorld world)
    {
        (_store, _ui, _grid, _keys, _terminal, _world) = (store, ui, grid, keys, terminal, world);
        _presses = UiCommandEvents.OnPressed<ToolCommand>(store, (command, _, _) => Press(command));
        Entity session = Session.Of(store);
        session.SetTag<CompareShown>(StartCompare.On);
        session.SetTag<CompareSwapped>(StartCompare.Swapped);
        if (StartMap is { } map)
            ShowMap(session, map);
        session.SetTag<SizeFull>(StartSize == ToolCommand.SizeFull);
        session.SetTag<SizeHalf>(StartSize == ToolCommand.SizeHalf);
        session.SetTag<SizeQuarter>(StartSize == ToolCommand.SizeQuarter);
    }

    public void Dispose() => _presses.Dispose();

    /// <summary>Does <paramref name="command"/> in the next update, as if its button were pressed.</summary>
    public void Press(ToolCommand command) => _pressed.Add(command);

    protected override void OnUpdateGroup()
    {
        ReadKeys();
        if (ShotAt is var (frame, large, path) && Session.Code(_store) is not null && ++_frames >= frame)
        {
            ShotAt = null;
            Session.Of(_store).AddComponent(new ShotRequested(large, path));
        }

        ToolCommand[] pressed = [.. _pressed];
        _pressed.Clear();
        foreach (ToolCommand command in pressed)
            Do(command);
    }

    private void Do(ToolCommand command)
    {
        Entity session = Session.Of(_store);
        SessionEditor editor = session.GetComponent<SessionEditor>();
        if (editor.Code is not { } code)
            return;
        if (IdeVerbs.TransportVerb(command) is { } verb)
        {
            _world.Send(verb);
            code.Focus();
            return;
        }
        switch (command)
        {
            case ToolCommand.Explorer or ToolCommand.Resources or ToolCommand.Data or ToolCommand.Perf or ToolCommand.Output or ToolCommand.Timeline: _ui.Show(command); break;
            case ToolCommand.Browse: _grid.Show(true); return;
            case ToolCommand.Search: session.EmitSignal(new SearchEverywhere()); return;
            case ToolCommand.Look: session.EmitSignal(new ToggleLook()); return;
            case ToolCommand.Project: ProjectSystem.Request(_store); return;
            case ToolCommand.Code: session.RemoveTag<GraphShown>(); code.ShowCode(); _ui.ShowView(ShaderViewMode.Code); break;
            case ToolCommand.Graph: session.AddTag<GraphShown>(); code.ShowsGraph = true; _ui.ShowView(ShaderViewMode.Graph); break;
            case ToolCommand.Spirv:
                session.RemoveTag<GraphShown>();
                code.ShowSpirv();
                _ui.ShowView(code.ShowsSpirv ? ShaderViewMode.Spirv : ShaderViewMode.Code);
                break;
            case ToolCommand.Triangles: Flip<TrianglesShown>(session); break;
            case ToolCommand.SizeFit or ToolCommand.SizeFull or ToolCommand.SizeHalf or ToolCommand.SizeQuarter:
                session.SetTag<SizeFull>(command == ToolCommand.SizeFull);
                session.SetTag<SizeHalf>(command == ToolCommand.SizeHalf);
                session.SetTag<SizeQuarter>(command == ToolCommand.SizeQuarter);
                ShowSize(session);
                break;
            case ToolCommand.Uv: Flip<UvShown>(session); break;
            case ToolCommand.Docs: Manual?.Open(); break;
            case ToolCommand.Inspect: code.Inspector.Flip(); break;
            case ToolCommand.Undefined or ToolCommand.Values or ToolCommand.Cost: ShowMap(session, command); break;
            case ToolCommand.Shot or ToolCommand.ShotLarge: session.AddComponent(new ShotRequested(command == ToolCommand.ShotLarge)); break;
            case ToolCommand.Compare: session.SetTag<CompareShown>(!session.Tags.Has<CompareShown>()); break;
            case ToolCommand.Swap:
                session.SetTag<CompareSwapped>(!session.Tags.Has<CompareSwapped>());
                session.AddTag<CompareShown>();
                break;
            case ToolCommand.Save: session.EmitSignal(new SaveStack()); break;
            case ToolCommand.SaveData: session.AddTag<DataSaveRequested>(); break;
            case ToolCommand.Revert: session.EmitSignal(new RevertStack()); return;
        }
        code.Focus();
    }

    /// <summary>
    /// The keys for what has no key of the code's: Shift+F12 a PNG of the preview (with Ctrl, 3840 wide), Ctrl+Alt+D the
    /// compare (with Shift, its sides swapped). Heard while the code has the keys too, not while the terminal does.
    /// </summary>
    private void ReadKeys()
    {
        if (_terminal())
            return;
        bool ctrl = _keys.IsDown(KeyCode.LeftControl) || _keys.IsDown(KeyCode.RightControl);
        bool shift = _keys.IsDown(KeyCode.LeftShift) || _keys.IsDown(KeyCode.RightShift);
        bool alt = _keys.IsDown(KeyCode.LeftAlt) || _keys.IsDown(KeyCode.RightAlt);
        if (ctrl && !shift && !alt && _keys.IsPressed(KeyCode.M))
            Press(ToolCommand.Docs);
        else if (shift && !alt && _keys.IsPressed(KeyCode.F12))
            Press(ctrl ? ToolCommand.ShotLarge : ToolCommand.Shot);
        else if (ctrl && alt && _keys.IsPressed(KeyCode.D))
            Press(shift ? ToolCommand.Swap : ToolCommand.Compare);
    }

    /// <summary>Turns pixel map <paramref name="map"/> on, every other one off; off when it was on.</summary>
    private void ShowMap(Entity session, ToolCommand map)
    {
        bool on = !(map switch
        {
            ToolCommand.Undefined => session.Tags.Has<UndefinedShown>(),
            ToolCommand.Values => session.Tags.Has<ValuesShown>(),
            _ => session.Tags.Has<CostShown>(),
        });
        session.SetTag<UndefinedShown>(on && map == ToolCommand.Undefined);
        session.SetTag<ValuesShown>(on && map == ToolCommand.Values);
        session.SetTag<CostShown>(on && map == ToolCommand.Cost);
        session.AddTag<CompileNow>();
    }

    /// <summary>The size the session's tags pick, given to the preview (the look bar lights it from the tags).</summary>
    public static void ShowSize(Entity session)
    {
        Tags tags = session.Tags;
        (uint, uint)? size = tags.Has<SizeFull>() ? (1920u, 1080u)
            : tags.Has<SizeHalf>() ? (960u, 540u)
            : tags.Has<SizeQuarter>() ? (480u, 270u)
            : null;
        if (session.GetComponent<SessionEditor>().Effect is { } effect)
            effect.Spine.Fixed = size;
    }

    /// <summary>Flips an overlay.</summary>
    private static void Flip<T>(Entity session) where T : struct, ITag
    {
        session.SetTag<T>(!session.Tags.Has<T>());
        session.GetComponent<SessionEditor>().Effect?.ShowOverlays(session.Tags.Has<TrianglesShown>(), session.Tags.Has<UvShown>());
    }
}
