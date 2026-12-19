using System.Runtime.InteropServices;
using Xanadu.GpuBridge;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary><c>ide.data</c>'s <c>IdeDataTab</c>: a watched resource's tab, its name (32 characters) and whether it is in front and an image.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeDataTab
{
    public const uint Chosen = 1, Image = 2;

    public IdeGameRow.Words Name;
    public uint Flags;
    private uint _pad0, _pad1, _pad2;
}

/// <summary><c>ui.ui2d_table</c>'s <c>TableColumn</c>: its name, what it holds, its lanes, the word of a row it starts at, its width in pixels.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeTableColumn
{
    public const uint Uint = 0, Int = 1, Float = 2, Bool = 3, Entity = 4;
    public const int Most = 64;

    public IdeGameRow.Words Name;
    public uint Kind, Lanes, Word;
    public float Width;
}

/// <summary>
/// What DATA shows of the watched resource in front: the rows sent (<see cref="Words"/>, <see cref="Stride"/> words each,
/// from row <see cref="First"/> of <see cref="Total"/>), their columns, and a bit a row for those that changed.
/// </summary>
internal sealed record IdeDataPage(IdeTableColumn[] Columns, int Stride, uint[] Words, uint[] Lit, long First, long Total)
{
    public static readonly IdeDataPage Empty = new([], 1, [], [], 0, 0);

    public int Rows => Words.Length / Stride;

    public bool Same(IdeDataPage other) => ReferenceEquals(this, other)
        || (Stride == other.Stride && First == other.First && Total == other.Total && IdeRowsBuilder.Same(Columns, other.Columns)
            && Words.AsSpan().SequenceEqual(other.Words) && Lit.AsSpan().SequenceEqual(other.Lit));
}

/// <summary>What the DATA panel wants (<c>ideDataQuery</c>): whether it shows, the rows in sight, and how the image looks.</summary>
internal readonly record struct IdeDataQuery(bool Shows, long Top, int Fits, int Channel, int Zoom, bool AutoRange, bool Plot, bool Before);

/// <summary>
/// The DATA panel (<c>ide.data</c>) across the bridge: the watched resources' tabs, the line saying what is shown and a
/// page of its rows, numbered and sent again each frame until the world acknowledges that number; back comes what the
/// panel wants (<see cref="Query"/>), which the next page is made around.
/// </summary>
internal sealed class IdeDataLink
{
    /// <summary>As many tabs, words a page and characters of the line as the panel takes.</summary>
    public const int MostTabs = 8, MostWords = 65536, MostLine = 128;

    /// <summary>What is shown is an image; nothing is watched; the rows can be shown as before the node the frame stopped at.</summary>
    public const uint Image = 1, None = 2, HasBefore = 4;

    private static readonly InboxId<IdeDockRow> AtInbox = new("ideDataAt"), LineInbox = new("ideDataLine");
    private static readonly InboxId<IdeDataTab> TabsInbox = new("ideDataTabs");
    private static readonly InboxId<IdeTableColumn> ColumnsInbox = new("ideDataColumns");
    private static readonly InboxId<uint> WordsInbox = new("ideDataWords"), LitInbox = new("ideDataLit");
    private static readonly OutboxId<uint> QueryOutbox = new("ideDataQuery");

    private IdeDataPage _page = IdeDataPage.Empty;
    private uint _number, _ack, _source;
    private string? _shown;

    public IdeDataQuery Query { get; private set; }

    /// <summary>The watched resources, the one in front marked.</summary>
    public IdeDataTab[] Tabs { get; set; } = [];

    /// <summary>The line: what is shown, how much of it, live or the held frame.</summary>
    public string Line { get; set; } = "";

    /// <summary><see cref="Image"/>, <see cref="None"/>, <see cref="HasBefore"/>.</summary>
    public uint Flags { get; set; }

    /// <summary>How many images the watched pool has; the panel's ◀ ▶ show past one.</summary>
    public int Images { get; set; } = 1;

    /// <summary>Shows <paramref name="page"/> of <paramref name="name"/>; another name starts at its first row.</summary>
    public void Show(string? name, IdeDataPage page)
    {
        if (name != _shown)
            (_shown, _source) = (name, _source + 1);
        else if (page.Same(_page))
            return;
        (_page, _number) = (page, _number + 1);
    }

    /// <summary>The world was made again: the page is sent anew.</summary>
    public void Restart() => _ack = 0;

    public void Read(IGpuBridge bridge)
    {
        if (bridge.ReadOutbox(QueryOutbox) is not { Length: >= 8 } query)
            return;
        _ack = query[0];
        Query = new IdeDataQuery(query[1] != 0, query[2], (int)query[3], (int)query[4], (int)query[5], query[6] != 0, (query[7] & 1) != 0, (query[7] & 2) != 0);
    }

    public void Send(IGpuBridge bridge)
    {
        string line = IdeRowsBuilder.Plain(Line);
        int chars = Math.Min(line.Length, MostLine);
        Span<IdeDockRow> at = bridge.WriteInbox(AtInbox, 3);
        at[0] = new IdeDockRow(_number, (uint)_page.Columns.Length, (uint)_page.Stride, (uint)_page.Rows);
        at[1] = new IdeDockRow((uint)_page.First, (uint)Math.Min(_page.Total, uint.MaxValue), Flags, (uint)Tabs.Length);
        at[2] = new IdeDockRow((uint)chars, (uint)Images, _source, 0);
        Tabs.CopyTo(bridge.WriteInbox(TabsInbox, Tabs.Length));
        Span<uint> text = MemoryMarshal.Cast<IdeDockRow, uint>(bridge.WriteInbox(LineInbox, MostLine / 16));
        text.Clear();
        for (int i = 0; i < chars; i++)
            text[i >> 2] |= (uint)(line[i] is >= ' ' and <= '~' ? line[i] : '?') << ((i & 3) * 8);
        if (_ack == _number + 1)
            return;
        _page.Columns.CopyTo(bridge.WriteInbox(ColumnsInbox, _page.Columns.Length));
        _page.Words.CopyTo(bridge.WriteInbox(WordsInbox, _page.Words.Length));
        _page.Lit.CopyTo(bridge.WriteInbox(LitInbox, _page.Lit.Length));
    }
}
