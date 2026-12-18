using System.Collections.Generic;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The shader IDE's own Spine world (Docs/engine.md §1.4): its panels as <c>ui.ui2d</c> trees, laid out, hit and drawn on
/// the GPU, beside the game's world (<see cref="IdeGame"/>) and never inside it: the game is rewound, reset and
/// recompiled; this world isn't. It is the IDE's layout (<c>Assets/Shaders/Spine/ide/layout.xs</c>): a dock over the body
/// whose tabs are its panels: the game's (<c>game_panel.xs</c>: the look bar, the viewport, the transport) and slots for
/// the CPU panels not moved yet. The host gives it the pointer and the keys (input), the tool's theme
/// (<c>uiTheme</c>), what it shows of the game (<see cref="State"/>, the <c>ideGame</c> inbox) and the asks CPU UI and the
/// palette pass on (<see cref="Say"/>, the <c>ideSays</c> inbox); it gives back asks (<c>ideAsks</c>), numbered so each is
/// carried out once, which the tool does to the game, and where its slots were laid out (<see cref="Place"/>), where the
/// host puts its own pictures. It runs on a <see cref="SpineStage"/>, as a game does, over the area it is given, drawn
/// see-through over the tool.
/// </summary>
internal sealed class IdeWorld : IDisposable
{
    /// <summary>
    /// The libraries before the panels: a plan's systems keep the order their modules come in wherever data alone
    /// orders them, so the panels' (which hear presses) must come after ui2d's and the input's.
    /// </summary>
    private const string Entry = "use engine.input;\nuse engine.text;\nuse ui.ui2d;\nuse ui.ui2d_draw;\nuse ui.ui2d_press;\n"
        + "use ui.ui2d_click;\nuse ui.ui2d_theme;\nuse ui.ui2d_menu;\nuse ui.ui2d_dragdrop;\nuse ui.ui2d_dock;\nuse ui.ui2d_tree;\n"
        + "use ide.asks;\nuse ide.words;\nuse ide.layout;\nuse ide.game_panel;\nuse ide.explorer;\nuse ide.world;\nuse ide.projects;\n";

    private const int MostSaid = 16, Slots = 9, MostFiles = 4096;
    private static readonly InboxId<IdeGameRow> GameInbox = new("ideGame");
    private static readonly InboxId<IdeSaid> SaysInbox = new("ideSays");
    private static readonly InboxId<Vector4> ThemeInbox = new("uiTheme");
    private static readonly InboxId<IdeProjectRow> ProjectsInbox = new("ideProjects");
    private static readonly InboxId<IdeFileRow> FilesInbox = new("ideFiles");
    private static readonly InboxId<IdeFilesAt> FilesAtInbox = new("ideFilesAt");
    private static readonly OutboxId<uint> FilesHeardOutbox = new("ideFilesHeard");
    private static readonly InboxId<IdeFileRow> EntitiesInbox = new("ideEntities");
    private static readonly InboxId<IdeFilesAt> EntitiesAtInbox = new("ideEntitiesAt");
    private static readonly OutboxId<uint> EntitiesHeardOutbox = new("ideEntitiesHeard");
    private static readonly OutboxId<uint> NamedOutbox = new("ideNamed");
    private static readonly OutboxId<uint> AsksOutbox = new("ideAsks");
    private static readonly OutboxId<uint> HeardOutbox = new("ideHeard");
    private static readonly OutboxId<Vector4> PlacesOutbox = new("idePlaces");
    private static readonly InboxId<IdeDockRow> DockWasInbox = new("ideDockWas");
    private static readonly OutboxId<uint> DockOutbox = new("ideDock");

    private readonly Handle _item;
    private readonly SpineStage _stage;
    private readonly Task<SpinePlan> _compiling;
    private readonly IdeDockKeep _dock = new();
    private readonly uint[] _said = new uint[MostSaid * 4];
    private readonly Rect2?[] _places = new Rect2?[Slots];
    private Vector4[] _theme = [];
    private int _themeVersion = -1;
    private Rect2 _area;
    private uint _done, _saying, _heard, _filesHeard, _entitiesHeard;
    private uint? _held;
    private MoonWorks.Input.ScanCode? _key;
    private bool _told;

    /// <param name="z">Where the world's picture sits among the root's items.</param>
    public IdeWorld(CanvasRenderer renderer, Handle root, int z)
    {
        _item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_item, root);
        CanvasServer.Current.SetZIndex(_item, z);
        _stage = new SpineStage(renderer, _item, "ide world") { SeeThrough = true };
        SpineBackend.LibraryPath ??= GamePaths.Full("Assets/Shaders/Library");
        string spine = GamePaths.Full("Assets/Shaders/Spine");
        _compiling = Task.Run(() => SpineModules.CompileWithImports([("ide.xs", Entry)], spine));
    }

    /// <summary>What the panels show of the game this frame.</summary>
    public IdeGameRow State;

    /// <summary>The projects the picker lists while <see cref="IdeGameRow.Picking"/> is set (<c>ide.projects</c>).</summary>
    public IdeProjectRow[] Projects = [];

    /// <summary>
    /// The explorer's rows (<c>ide.explorer</c>), numbered by <see cref="FilesNumber"/>: the host sends them again each
    /// frame until the world says it took that number.
    /// </summary>
    public IdeFileRow[] Files = [];

    /// <summary>Moves on whenever <see cref="Files"/> is a new list.</summary>
    public uint FilesNumber;

    /// <summary>
    /// The WORLD tree's rows (<c>ide.world</c>): the game's entities, numbered by <see cref="EntitiesNumber"/> and sent until
    /// the world took that number, with how many entities the game's world has and whether it is a Spine world at all.
    /// </summary>
    public IdeFileRow[] Entities = [];

    /// <summary>Moves on whenever <see cref="Entities"/> is a new list.</summary>
    public uint EntitiesNumber;

    /// <summary>How many entities the game's world has (more than <see cref="Entities"/> past what a list holds); null: no Spine world.</summary>
    public int? EntitiesTotal;

    /// <summary>Whether the WORLD tree shows (its tab in front): the game's world is listed only then.</summary>
    public bool WorldShows { get; private set; }

    /// <summary>Whether the world has the keys (a tree of its panels is typed into): the game doesn't get them meanwhile.</summary>
    public bool Types { get; private set; }

    /// <summary>The newest name typed into an explorer row: the number of the rename ask it goes with, the row's key, the name.</summary>
    public (uint Ask, uint Key, string Name) Named { get; private set; }

    /// <summary>Whether every ask passed on (<see cref="Say"/>) has come back heard: carried out or dropped.</summary>
    public bool Settled => _heard >= _saying;

    /// <summary>Whether the world holds the pointer (a menu open, a press or drag under way): it is the world's wherever it is.</summary>
    public bool Holds { get; private set; }

    /// <summary>
    /// Passes an ask on to the world for CPU UI that hasn't moved to it yet (the palette, the clips' timeline, a script):
    /// the world takes it, if the game can, in its own numbered list, as if one of its buttons asked.
    /// </summary>
    public void Say(uint verb, float value = 0f)
    {
        uint number = ++_saying;
        int at = (int)(number % MostSaid) * 4;
        (_said[at], _said[at + 1], _said[at + 2], _said[at + 3]) = (number, verb, 1u, BitConverter.SingleToUInt32Bits(value));
    }

    /// <summary>Where slot <paramref name="slot"/> (<c>IdeSlot*</c>) was last laid out, on the window; null until it was, or while its tab is hidden.</summary>
    public Rect2? Place(int slot) => slot < Slots ? _places[slot] : null;

    /// <summary>
    /// Once a frame, in the update: the world over <paramref name="area"/>, the pointer at <paramref name="pointer"/>
    /// (its buttons only while <paramref name="over"/>, or <paramref name="held"/> in their place: a scripted press), the
    /// keys while <paramref name="keys"/> (or <paramref name="key"/> alone while a script holds it), and the asks its finished frames made that weren't carried out yet, oldest
    /// first.
    /// </summary>
    public List<IdeAsk> Tick(MoonWorks.Input.Inputs inputs, Rect2 area, Vector2 pointer, bool over, bool keys, float time, uint? held = null, MoonWorks.Input.ScanCode? key = null)
    {
        (_held, _key) = (held, key);
        List<IdeAsk> asks = [];
        if (!Ready())
            return asks;
        if (area != _area)
            _stage.Place(_area = area);
        State.Size = area.Size;
        _stage.UseClock(time);
        _stage.Play(inputs, pointer, keys, buttons: over);
        if (_stage.World is not { } world)
            return asks;
        IGpuBridge bridge = world.Bridge;
        ReadOnlySpan<uint> words = bridge.ReadOutbox(AsksOutbox);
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
        if (bridge.ReadOutbox(HeardOutbox) is { Length: >= 3 } heard)
            (_heard, Holds, Types) = (Math.Max(_heard, heard[0]), heard[1] != 0, heard[2] != 0);
        if (bridge.ReadOutbox(FilesHeardOutbox) is { Length: >= 1 } filesHeard)
            _filesHeard = filesHeard[0];
        if (bridge.ReadOutbox(EntitiesHeardOutbox) is { Length: >= 2 } entitiesHeard)
            (_entitiesHeard, WorldShows) = (entitiesHeard[0], entitiesHeard[1] != 0);
        if (bridge.ReadOutbox(NamedOutbox) is { Length: >= 16 } named && named[12] != Named.Ask)
            Named = (named[12], named[13], NameOf(named[..12]));
        _dock.Now(bridge.ReadOutbox(DockOutbox), Holds);
        ReadOnlySpan<Vector4> places = bridge.ReadOutbox(PlacesOutbox);
        for (int slot = 0; slot < Math.Min(places.Length, Slots); slot++)
        {
            Vector4 p = places[slot];
            _places[slot] = p.Z > 0f && p.W > 0f ? new Rect2(area.Position + new Vector2(p.X, p.Y), new Vector2(p.Z, p.W)) : null;
        }
        return asks;
    }

    /// <summary>Runs the world's frame, offscreen, before the canvas draws: the pointer's mount, the theme, the game's state and the asks passed on first.</summary>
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
        _dock.Was(System.Runtime.InteropServices.MemoryMarshal.Cast<IdeDockRow, uint>(bridge.WriteInbox(DockWasInbox, _dock.WasRows)));
        Projects.AsSpan(0, Math.Min(Projects.Length, 16)).CopyTo(bridge.WriteInbox(ProjectsInbox, Math.Min(Projects.Length, 16)));
        int files = Math.Min(Files.Length, MostFiles);
        bridge.WriteInbox(FilesAtInbox, 1)[0] = new IdeFilesAt(FilesNumber, (uint)files, 0, 0);
        if (_filesHeard != FilesNumber + 1)
            Files.AsSpan(0, files).CopyTo(bridge.WriteInbox(FilesInbox, files));
        int entities = Math.Min(Entities.Length, MostFiles);
        bridge.WriteInbox(EntitiesAtInbox, 1)[0] = new IdeFilesAt(EntitiesNumber, (uint)entities, (uint)(EntitiesTotal ?? 0), EntitiesTotal is null ? 0u : 1u);
        if (_entitiesHeard != EntitiesNumber + 1)
            Entities.AsSpan(0, entities).CopyTo(bridge.WriteInbox(EntitiesInbox, entities));
        if (_themeVersion != UiThemes.Version || _theme.Length == 0)
            (_theme, _themeVersion) = (IdeTheme.Rows(), UiThemes.Version);
        _theme.AsSpan().CopyTo(bridge.WriteInbox(ThemeInbox, _theme.Length));
        int said = (int)Math.Min(_saying, MostSaid);
        Span<uint> says = System.Runtime.InteropServices.MemoryMarshal.Cast<IdeSaid, uint>(bridge.WriteInbox(SaysInbox, said));
        for (int i = 0; i < said; i++)
            _said.AsSpan((int)((_saying - (uint)said + 1 + (uint)i) % MostSaid) * 4, 4).CopyTo(says[(i * 4)..]);
        SpineFrame frame = _stage.LiveFrame();
        if (_held is { } held)
            frame = frame with { Input = frame.Input with { Pointer = frame.Input.Pointer with { Held = held } } };
        if (_key is { } key)
        {
            uint[] keys = new uint[frame.Input.Keys.Length];
            keys[(int)key >> 5] |= 1u << ((int)key & 31);
            frame = frame with { Input = frame.Input with { Keys = keys } };
        }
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
        (_done, _filesHeard, _entitiesHeard) = (0, 0, 0);
        return true;
    }

    /// <summary>Words of four characters a uint, low byte first, to the first 0.</summary>
    private static string NameOf(ReadOnlySpan<uint> words)
    {
        var name = new System.Text.StringBuilder();
        foreach (uint word in words)
        {
            for (int i = 0; i < 4; i++)
            {
                char c = (char)((word >> (i * 8)) & 0xFF);
                if (c == 0)
                    return name.ToString();
                name.Append(c);
            }
        }
        return name.ToString();
    }

    public void Dispose()
    {
        _stage.Dispose();
        CanvasServer.Current.Free(_item);
    }
}
