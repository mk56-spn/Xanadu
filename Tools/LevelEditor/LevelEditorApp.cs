using System;
using System.Numerics;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using MoonWorks.Graphics;
using MoonWorks.Input;
using Xanadu.Core;
using Xanadu.Core.Storage;
using Xanadu.Host;
using Xanadu.Model.Levels;
using Xanadu.Screens.Settings;
using Xanadu.Slang.Spine;
using Xanadu.Storage.Levels;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Tools.LevelEditor;

/// <summary>
/// The GPU level editor app: a sibling to <c>Tools/Shaders</c> sharing the editor <see cref="Ui.Ecs.Ui.Tree.Shell"/>
/// and <see cref="SpineStage"/>. Starts as an empty editor; pressing PLAY runs the chosen Spine stack (by default
/// <c>launcher/launcher</c> with its song) inside the 16:9 viewport (or fullscreen with F5), and STOP / Esc stops
/// playback and returns to the editor. The stack comes from <c>--stack=&lt;path&gt;</c> through <see cref="HostStacks"/>,
/// the same path the game exe runs.
/// </summary>
internal sealed class LevelEditorApp : HostApp
{
    private const string DefaultStack = "launcher/launcher";
    private const string DefaultSongSlug = "natsu-no-mirage";

    static LevelEditorApp() => Xanadu.Storage.GameFiles.Install();

    private readonly LevelEditorLayout _ui;
    private readonly SpineStage _stage;
    private readonly Handle _stageLayer;
    private readonly IDisposable _commands;
    private readonly string _stack;
    private SpinePlan? _plan;
    private bool _playing;
    private bool _fullscreen;
    private float _playTime;
    private Vector2 _fittedFor = new(-1f);
    private Rect2 _placedArea;
    private bool _faultReported;

    public LevelEditorApp(HostWindowOptions window, bool startPlaying = false, string? stack = null)
        : base("Xanadu Level Editor", window)
    {
        _stack = stack ?? DefaultStack;
        string songLabel = ResolveSongLabel();
        _ui = new LevelEditorLayout(Entities, songLabel, HostStacks.ModuleOf(_stack));
        _stageLayer = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_stageLayer, Canvas.RootHandle);
        CanvasServer.Current.SetZIndex(_stageLayer, 50);
        _stage = new SpineStage(Renderer, _stageLayer, "level editor gameplay") { Watched = true, Timed = true };

        _commands = UiCommandEvents.OnPressed<LevelEditorCommand>(Entities, (cmd, _, _) => Handle(cmd));

        var systems = new SystemRoot(Entities, "LevelEditor")
        {
            new LookSystem(Entities),
        };
        UseSystems(systems);

        _ui.SetPlaying(false, false);
        if (startPlaying)
            StartPlaying();
    }

    private static string ResolveSongLabel()
    {
        SongStore store = new(catalogPath: GamePaths.Full(SongStore.CatalogFile));
        foreach (SongDocument song in store.LoadAll())
        {
            if (song.Slug.Contains(DefaultSongSlug, StringComparison.OrdinalIgnoreCase))
                return $"{song.Title} — {song.Artist}";
        }
        return "No song loaded";
    }

    private void Handle(LevelEditorCommand command)
    {
        switch (command)
        {
            case LevelEditorCommand.Play:
                StartPlaying();
                break;
            case LevelEditorCommand.Stop:
                StopPlaying();
                break;
            case LevelEditorCommand.Reset:
                if (_playing)
                {
                    _playTime = 0f;
                    _stage.Restart();
                }
                else
                {
                    StartPlaying();
                }
                break;
            case LevelEditorCommand.Fullscreen:
                _fullscreen = !_fullscreen;
                if (_fullscreen && !_playing)
                    StartPlaying();
                else
                    _ui.SetPlaying(_playing, _fullscreen);
                break;
        }
    }

    private void StartPlaying()
    {
        _plan ??= HostStacks.Compile(_stack);
        _playing = true;
        _playTime = 0f;
        _faultReported = false;
        _placedArea = default;
        _stage.Show(_plan, keep: false);
        _ui.SetPlaying(true, _fullscreen);
    }

    private void StopPlaying()
    {
        if (!_playing && !_fullscreen)
            return;
        _playing = false;
        _fullscreen = false;
        _playTime = 0f;
        _stage.Hide();
        _ui.SetPlaying(false, false);
        _ui.SetClock(0f);
    }

    protected override void Tick(float delta, float time)
    {
        if (!TerminalOpen)
        {
            if (Inputs.Keyboard.IsPressed(KeyCode.Escape) && _playing)
                StopPlaying();
            else if (Inputs.Keyboard.IsPressed(KeyCode.F5))
                Handle(LevelEditorCommand.Fullscreen);
            else if (Inputs.Keyboard.IsPressed(KeyCode.Space))
                Handle(_playing ? LevelEditorCommand.Stop : LevelEditorCommand.Play);
        }

        if (!UiLayout.Settled(_ui.Shell.CentreRegion))
            return;

        Vector2 centre = UiLayout.Box(_ui.Shell.CentreRegion).Size;
        if (centre != _fittedFor && centre.X > 0f)
        {
            _fittedFor = centre;
            _ui.FitViewport(centre);
        }

        if (!_playing)
            return;

        _playTime += delta;
        _ui.SetClock(_playTime);

        Rect2 area = _fullscreen ? new Rect2(0f, 0f, Width, Height) : UiLayout.Box(_ui.Viewport);
        if (area != _placedArea && area.Size.X > 0f && area.Size.Y > 0f)
        {
            _placedArea = area;
            _stage.Place(area);
        }

        _stage.UpdateHost();
        _stage.UseClock(_playTime);
        PointerAt at = _ui.Viewport.Entity.GetComponent<PointerAt>();
        Vector2 pointer = _fullscreen
            ? new Vector2(Inputs.Mouse.X, Inputs.Mouse.Y)
            : area.Position + at.Fraction * area.Size;
        _stage.Play(Inputs, pointer, keys: !TerminalOpen, buttons: _fullscreen || at.Over);

        if (_stage.Fault is { } fault && !_faultReported)
        {
            _faultReported = true;
            Console.Error.WriteLine($"{_stack} stopped: {fault}");
        }
    }

    protected override void RenderOffscreen(MoonWorks.Graphics.CommandBuffer commands)
    {
        if (_playing)
            _stage.Run(commands, _stage.LiveFrame());
    }

    protected override void Shutdown()
    {
        _commands.Dispose();
        _stage.Dispose();
        if (_stageLayer.IsValid)
            CanvasServer.Current.Free(_stageLayer);
    }
}
