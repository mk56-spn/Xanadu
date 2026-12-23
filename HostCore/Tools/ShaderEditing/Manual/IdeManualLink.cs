using System.Collections.Generic;
using System.Linq;
using Xanadu.GpuBridge;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The Manual across the bridge (<c>ide.manual</c>): in go its three columns' rows, numbered and sent again each frame until
/// the world took that number, and where the example runs on the page; out come whether it shows, what is typed in its field,
/// and the number being dragged.
/// </summary>
internal sealed class IdeManualLink
{
    private const int MostRows = 384, MostPieces = 1152;
    private static readonly InboxId<IdeDockRow> AtInbox = new("ideManualAt");
    private static readonly InboxId<ManualRow> RowsInbox = new("ideManualRows");
    private static readonly InboxId<ManualPiece> PiecesInbox = new("ideManualPieces");
    private static readonly InboxId<Vector4> PictureInbox = new("ideManualPicture"), InksInbox = new("ideManualInks");
    private static readonly OutboxId<uint> StateOutbox = new("ideManualState"), TypedOutbox = new("ideManualTyped");

    private ManualRow[] _rows = [];
    private ManualPiece[] _pieces = [];
    private readonly IdeDockRow[] _parts = new IdeDockRow[3];
    private uint _number, _taken, _page;

    /// <summary>Whether the Manual is the section shown.</summary>
    public bool Shows { get; private set; }

    /// <summary>What is typed in "What do you want to do?".</summary>
    public string Typed { get; private set; } = "";

    /// <summary>The drag of the example's number: whether one is under way, the drags so far, and how far to the right this one is.</summary>
    public (bool Held, uint Count, float Distance) Drag { get; private set; }

    /// <summary>Where on the page the example runs; no width without one.</summary>
    public Rect2 Picture { get; set; }

    /// <summary>The columns' rows. A new <paramref name="page"/> starts at its top.</summary>
    public void Show(IReadOnlyList<ManualRows> columns, uint page)
    {
        var rows = new List<ManualRow>();
        var pieces = new List<ManualPiece>();
        for (int c = 0; c < _parts.Length; c++)
        {
            int rowCount = Math.Min(columns[c].Rows.Count, MostRows), pieceCount = Math.Min(columns[c].Pieces.Count, MostPieces);
            _parts[c] = new IdeDockRow((uint)rows.Count, (uint)rowCount, (uint)pieces.Count, (uint)pieceCount);
            rows.AddRange(columns[c].Rows.Take(rowCount));
            pieces.AddRange(columns[c].Pieces.Take(pieceCount));
        }
        (_rows, _pieces, _page) = ([.. rows], [.. pieces], page);
        _number++;
    }

    /// <summary>The world was made again: the rows are sent anew.</summary>
    public void Restart() => (_taken, Shows) = (0, false);

    public void Read(IGpuBridge bridge)
    {
        if (bridge.ReadOutbox(StateOutbox) is { Length: >= 8 } state)
        {
            (_taken, Shows) = (state[0], state[1] != 0);
            Drag = (state[2] != 0, state[3], BitConverter.UInt32BitsToSingle(state[4]));
        }
        if (bridge.ReadOutbox(TypedOutbox) is not { Length: >= 16 } typed)
            return;
        Span<char> text = stackalloc char[64];
        int count = 0;
        while (count < text.Length && (char)((typed[count >> 2] >> ((count & 3) * 8)) & 0xFF) is not '\0' and var c)
            text[count++] = c;
        if (!text[..count].SequenceEqual(Typed))
            Typed = new string(text[..count]);
    }

    public void Send(IGpuBridge bridge)
    {
        Span<IdeDockRow> at = bridge.WriteInbox(AtInbox, 4);
        at[0] = new IdeDockRow(_number, _page, 0, 0);
        _parts.CopyTo(at[1..]);
        bridge.WriteInbox(PictureInbox, 1)[0] = new Vector4(Picture.Position.X, Picture.Position.Y, Picture.Size.X, Picture.Size.Y);
        UiThemeRoles theme = UiThemes.All[UiThemes.IndexOf(UiThemes.Tools)];
        Span<Vector4> inks = bridge.WriteInbox(InksInbox, ManualRows.Kinds.Length);
        for (int i = 0; i < inks.Length; i++)
        {
            Color c = UiPaint.Resolve(SlangTokenColours.Of(ManualRows.Kinds[i]), theme);
            inks[i] = new Vector4(c.R, c.G, c.B, c.A);
        }
        if (_taken == _number + 1 || _rows.Length == 0 || _pieces.Length == 0)
            return;
        _rows.CopyTo(bridge.WriteInbox(RowsInbox, _rows.Length));
        _pieces.CopyTo(bridge.WriteInbox(PiecesInbox, _pieces.Length));
    }
}
