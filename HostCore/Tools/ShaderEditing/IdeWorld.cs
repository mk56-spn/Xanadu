using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The shader IDE's own Spine world (Docs/engine.md §1.4): its new panels as <c>ui.ui2d</c> trees, laid out, hit and
/// drawn on the GPU, beside the game's world (<see cref="IdeGame"/>) and never inside it: the game is rewound, reset and
/// recompiled; this world isn't. Its first panel is the game's bar (<c>Assets/Shaders/Spine/ide/game_bar.xs</c>). The
/// host gives it the pointer (input, and its tree's mount) and what it shows of the game (<see cref="State"/>, the
/// <c>ideGame</c> inbox); it gives back asks (<c>ideAsks</c>), numbered so each is carried out once, which the tool does
/// to the game. It runs on a <see cref="SpineStage"/>, as a game does, over the area its panel is laid out in.
/// </summary>
internal sealed class IdeWorld : IDisposable
{
    /// <summary>
    /// The libraries before the panels: a plan's systems keep the order their modules come in wherever data alone
    /// orders them, so the panels' (which hear presses) must come after ui2d's and the input's.
    /// </summary>
    private const string Entry = "use engine.input;\nuse engine.text;\nuse ui.ui2d;\nuse ui.ui2d_draw;\nuse ui.ui2d_press;\nuse ide.game_bar;\n";
    private static readonly InboxId<IdeGameRow> GameInbox = new("ideGame");
    private static readonly OutboxId<uint> AsksOutbox = new("ideAsks");

    private readonly Handle _item;
    private readonly SpineStage _stage;
    private readonly Task<SpinePlan> _compiling;
    private Rect2 _area;
    private uint _done;
    private uint? _held;
    private bool _told;

    /// <param name="z">Where the world's picture sits among the root's items.</param>
    public IdeWorld(CanvasRenderer renderer, Handle root, int z)
    {
        _item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_item, root);
        CanvasServer.Current.SetZIndex(_item, z);
        _stage = new SpineStage(renderer, _item, "ide world");
        SpineBackend.LibraryPath ??= GamePaths.Full("Assets/Shaders/Library");
        string spine = GamePaths.Full("Assets/Shaders/Spine");
        _compiling = Task.Run(() => SpineModules.CompileWithImports([("ide.xs", Entry)], spine));
    }

    /// <summary>What the game's bar shows of the game this frame.</summary>
    public IdeGameRow State;

    /// <summary>
    /// Once a frame, in the update: the world over <paramref name="area"/>, the pointer at <paramref name="pointer"/>
    /// (its buttons only while <paramref name="over"/>, or <paramref name="held"/> in their place: a scripted press),
    /// and the asks its finished frames made that weren't carried out yet, oldest first.
    /// </summary>
    public List<IdeAsk> Tick(MoonWorks.Input.Inputs inputs, Rect2 area, Vector2 pointer, bool over, float time, uint? held = null)
    {
        _held = held;
        List<IdeAsk> asks = [];
        if (!Ready())
            return asks;
        if (area != _area)
            _stage.Place(_area = area);
        State.Size = area.Size;
        _stage.UseClock(time);
        _stage.Play(inputs, pointer, keys: false, buttons: over);
        if (_stage.World is not { } world)
            return asks;
        ReadOnlySpan<uint> words = world.Bridge.ReadOutbox(AsksOutbox);
        uint newest = _done;
        for (int at = 0; at + 3 < words.Length; at += 4)
        {
            uint number = words[at];
            if (number <= _done)
                continue;
            asks.Add(new IdeAsk(number, words[at + 1], words[at + 2], BitConverter.UInt32BitsToSingle(words[at + 3])));
            newest = Math.Max(newest, number);
        }
        _done = newest;
        asks.Sort((a, b) => a.Number.CompareTo(b.Number));
        return asks;
    }

    /// <summary>Runs the world's frame, offscreen, before the canvas draws: the pointer's mount and the game's state in first.</summary>
    public void Render(CommandBuffer commands)
    {
        if (_stage.World is not { } world || _stage.Plan is null)
            return;
        IGpuBridge bridge = world.Bridge;
        Vector2 pointer = _stage.Live.Pointer.At;
        bridge.WriteInbox(SpineCanvasBridge.UiTrees, 1)[0] = new SpineUiTreeMount
        {
            Basis = new Vector4(1f, 0f, 0f, 1f),
            Origin = new Vector4(0f, 0f, pointer.X, pointer.Y),
            Tint = Vector4.One,
            Clip = new Vector4(0f, 0f, State.Size.X, State.Size.Y),
            DrawnThisFrame = 1u,
        };
        bridge.WriteInbox(GameInbox, 1)[0] = State;
        SpineFrame frame = _stage.LiveFrame();
        if (_held is { } held)
            frame = frame with { Input = frame.Input with { Pointer = frame.Input.Pointer with { Held = held } } };
        _stage.Run(commands, frame);
    }

    /// <summary>Whether the plan is up: it compiles off the main thread at start, and loads on the first frame after.</summary>
    private bool Ready()
    {
        if (_stage.Plan is not null)
            return true;
        if (!_compiling.IsCompleted)
            return false;
        if (_compiling.IsFaulted)
        {
            if (!_told)
                Console.Error.WriteLine($"the IDE's world didn't compile: {_compiling.Exception?.InnerException?.Message}");
            _told = true;
            return false;
        }
        _stage.Show(_compiling.Result);
        _done = 0;
        return true;
    }

    public void Dispose()
    {
        _stage.Dispose();
        CanvasServer.Current.Free(_item);
    }
}

/// <summary>
/// An ask of the IDE's world: its number (from 1, in the order asked), what it asks (<c>IdeAsk*</c>), the buttons that
/// asked, and what with (a seek's seconds).
/// </summary>
internal readonly record struct IdeAsk(uint Number, uint Verb, uint Buttons, float Value)
{
    public const uint Toggle = 1, Step = 2, Fast = 3, BackSecond = 4, Replay = 5, Snap = 6, Restore = 7, Reset = 8, Tape = 9, PlayWaiting = 10, Seek = 11;
    /// <summary>Scenes (Docs/engine.md step 5): edit, play from a snapshot, stop back to it, save the scene to its file.</summary>
    public const uint Edit = 12, Play = 13, Stop = 14, SaveScene = 15;
    /// <summary>Backups (Docs/engine.md step 6): step one frame back, save the world to its file, load it back.</summary>
    public const uint BackFrame = 16, SaveWorld = 17, LoadWorld = 18;
}

/// <summary><c>ide.game_bar</c>'s <c>IdeGameState</c>: the game as the bar shows it (<see cref="IdeWorld.State"/>).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeGameRow
{
    public const uint Runs = 1, Paused = 2, Replaying = 4, Waiting = 8, Stopped = 16, Busy = 32, World = 64, Snapped = 128;

    /// <summary>The game's name and the waiting stack's, four characters a uint, low byte first; 32 each, cut there.</summary>
    public Words GameName, WaitingName;
    public Vector2 Size;
    public uint Flags, Frame;
    public float Time;
    public uint TapeAt, TapeCount;
    public float TapeEnd;
    public float ReachStart;

    [InlineArray(8)]
    public struct Words
    {
        private uint _word;

        public static Words Of(string? text)
        {
            var words = new Words();
            for (int i = 0; text is not null && i < Math.Min(text.Length, 32); i++)
                words[i >> 2] |= (uint)(text[i] is >= ' ' and <= '~' ? text[i] : '?') << ((i & 3) * 8);
            return words;
        }
    }
}
