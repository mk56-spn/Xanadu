using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary><c>ide.design</c>'s <c>DesignWidget</c>: where the game laid a scene's widget out, its row in the tree, the rows it is with what is inside, its parent's row and what it is.</summary>
[StructLayout(LayoutKind.Sequential)]
internal record struct IdeDesignWidget(Vector4 Rect, uint Row, uint Size, uint Parent, uint Flags)
{
    public const uint Container = 1, Stacked = 2, Horizontal = 4, Free = 8;
}

/// <summary>
/// Something done to the scenes' widgets in the UI section: to the widget at <see cref="Row"/> (<see cref="NoRow"/>: none).
/// <see cref="A"/> is what is added, the container's row, or the sides a resize moved (1 the right, 2 the bottom, 4 the left, 8 the top), <see cref="Before"/> the row it goes before, <see cref="At"/> a place in the container or a size.
/// </summary>
internal readonly record struct DesignAct(uint Act, uint Row, uint A, uint Before, Vector2 At)
{
    public const uint NoRow = uint.MaxValue;
    public const uint Select = 1, Add = 2, Drop = 3, Resize = 4, SelectParent = 5, MoveUp = 6, MoveDown = 7, Copy = 8, Delete = 9, NewScreen = 10, AddAt = 11, Nudge = 14;

    /// <summary>
    /// A property set: <see cref="A"/> is its row's place and, from bit 16, which of its numbers, <see cref="Before"/> the
    /// number the rows had, and the value is <see cref="At"/>'s first or, for a text, <see cref="Text"/>. At's second is 1 when the edit is done, 0 while it goes on.
    /// </summary>
    public const uint SetProp = 12, SetText = 13;
    public string Text { get; init; } = "";
}

/// <summary>
/// The UI section's channels on the IDE's world (<c>Assets/Shaders/Spine/ide/design.xs</c>): the scenes' rows, numbered and
/// sent until the world took them; where the widgets are, the selected one and a note, every frame; and back the acts,
/// each given out once. An act on rows other than the newest is dropped: what it was about may be elsewhere by now.
/// </summary>
internal sealed class IdeDesignLink
{
    public const int Most = 256;
    private const int ActRows = 16, NoteChars = 64, TextAt = 4 + ActRows * 8, TextWords = IdePropsLink.TextChars / 4;
    private static readonly InboxId<IdeFileRow> RowsInbox = new("ideDesignRows");
    private static readonly InboxId<IdeDesignWidget> WidgetsInbox = new("ideDesignWidgets");
    private static readonly InboxId<IdeDockRow> AtInbox = new("ideDesignAt"), NoteInbox = new("ideDesignNote");
    private static readonly OutboxId<uint> AskOutbox = new("ideDesignAsk");
    private static readonly OutboxId<Vector4> ViewOutbox = new("ideDesignView");

    private readonly Queue<DesignAct> _acts = [];
    private IdeFileRow[] _rows = [];
    private uint _number, _taken, _done;

    /// <summary>Whether the section shows.</summary>
    public bool Shows { get; private set; }

    /// <summary>The widgets the game laid out, in draw order.</summary>
    public IdeDesignWidget[] Widgets { get; set; } = [];

    /// <summary>The selected widget's row.</summary>
    public uint Selected { get; set; } = DesignAct.NoRow;

    /// <summary>The size of the game's target in pixels.</summary>
    public (uint Width, uint Height) Target { get; set; } = (1920, 1080);

    /// <summary>Where the canvas wants the game's left top, on the window, and the pixels one of the game's takes; null until it says.</summary>
    public (Vector2 At, float Scale)? View { get; private set; }

    /// <summary>
    /// The <see cref="View"/> the game's picture is drawn through this frame, sent back: the canvas draws its outlines
    /// through it, so they never part from a picture that is a frame or two behind. Null while the host doesn't place it.
    /// </summary>
    public (Vector2 At, float Scale)? Drawn { get; set; }
    private Vector2 _origin;

    /// <summary>The game on screen hasn't the scenes' entities yet; the open file has no scene.</summary>
    public bool Busy { get; set; }
    public bool NoScene { get; set; }

    /// <summary>A Spine game is shown, so there is something to zoom.</summary>
    public bool HasGame { get; set; }

    /// <summary>How many edits aren't saved; <see cref="TextOnly"/> when only the code has some.</summary>
    public int Unsaved { get; set; }
    public const int TextOnly = -1;

    /// <summary>The selected widget's properties, at the section's right.</summary>
    public IdePropsLink Props { get; } = new();

    /// <summary>What the last act came to; the world shows its first 64 characters.</summary>
    public string Note { get; set; } = "";

    public void Show(IdeFileRow[] rows)
    {
        if (!IdeRowsBuilder.Same(rows, _rows))
            (_rows, _number) = (rows, _number + 1);
    }

    /// <summary>The next act that wasn't given out yet; null for none.</summary>
    public DesignAct? Next() => _acts.TryDequeue(out DesignAct act) ? act : null;

    /// <summary>The world was made again: it has heard nothing.</summary>
    public void Restart() => (_taken, _done, View, Drawn) = (0, 0, null, null);

    /// <param name="origin">Where the IDE's world is on the window.</param>
    public void Read(IGpuBridge bridge, Vector2 origin)
    {
        _origin = origin;
        View = bridge.ReadOutbox(ViewOutbox) is [{ Z: > 0f } view, ..] ? (origin + new Vector2(view.X, view.Y), view.Z) : null;
        ReadOnlySpan<uint> words = bridge.ReadOutbox(AskOutbox);
        if (words.Length < TextAt + TextWords)
            return;
        (_taken, Shows) = (words[0], words[1] != 0);
        uint newest = words[2];
        for (uint n = Math.Max(_done, newest - Math.Min(newest, ActRows)) + 1; n <= newest; n++)
        {
            ReadOnlySpan<uint> act = words.Slice(4 + (int)((n - 1) % ActRows) * 8, 8);
            // The rows an act names are the ones on screen when it was done; adding and selecting nothing name none.
            if (act[0] == n && (act[3] == _number || act[2] == DesignAct.NoRow))
                _acts.Enqueue(new DesignAct(act[1], act[2], act[4], act[5], new Vector2(BitConverter.UInt32BitsToSingle(act[6]), BitConverter.UInt32BitsToSingle(act[7])))
                {
                    Text = act[1] == DesignAct.SetText ? IdePropsLink.Unpacked(words.Slice(TextAt, TextWords)) : "",
                });
        }
        _done = newest;
    }

    public void Send(IGpuBridge bridge)
    {
        Span<IdeDockRow> at = bridge.WriteInbox(AtInbox, 3);
        int widgets = Math.Min(Widgets.Length, Most);
        at[0] = new IdeDockRow(_number, (uint)_rows.Length, (uint)widgets, (Busy ? 1u : 0u) | (NoScene ? 2u : 0u) | (HasGame ? 4u : 0u));
        at[1] = new IdeDockRow(Selected, Target.Width, Target.Height, unchecked((uint)Unsaved));
        Vector2 drawn = Drawn is { } shown ? shown.At - _origin : default;
        at[2] = new IdeDockRow(BitConverter.SingleToUInt32Bits(drawn.X), BitConverter.SingleToUInt32Bits(drawn.Y), BitConverter.SingleToUInt32Bits(Drawn?.Scale ?? 0f), 0);
        if (_taken != _number + 1)
            _rows.CopyTo(bridge.WriteInbox(RowsInbox, _rows.Length));
        if (!Shows)
            return;
        Props.Send(bridge);
        Widgets.AsSpan(0, widgets).CopyTo(bridge.WriteInbox(WidgetsInbox, widgets));
        string note = IdeRowsBuilder.Plain(Note);
        IdeLine.Words128 words = IdeLine.Words128.Of(note.Length <= NoteChars ? note : note[..(NoteChars - 3)] + "...");
        ((ReadOnlySpan<uint>)words)[..(NoteChars / 4)].CopyTo(MemoryMarshal.Cast<IdeDockRow, uint>(bridge.WriteInbox(NoteInbox, NoteChars / 16)));
    }
}
