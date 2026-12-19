using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary><c>ui.ui2d_lines</c>' <c>UiLine</c>: its head (32 characters), its words (128), the key its click raises, how it looks.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeLine
{
    /// <summary>The line is lit; it can be clicked.</summary>
    public const uint Lit = 1, Clicks = 2;

    public IdeGameRow.Words Head;
    public Words128 Words;
    public uint Key, Flags;

    /// <summary>RGBA8, red low: the words' (0: the theme's text) and the bar's before the line (0: none).</summary>
    public uint Colour, Swatch;

    /// <summary>A hundred and twenty-eight characters, four a uint, low byte first; past them cut.</summary>
    [InlineArray(32)]
    public struct Words128
    {
        public const int Most = 128;
        private uint _word;

        public static Words128 Of(string text)
        {
            var words = new Words128();
            for (int i = 0; i < Math.Min(text.Length, Most); i++)
                words[i >> 2] |= (uint)(text[i] is >= ' ' and <= '~' ? text[i] : '?') << ((i & 3) * 8);
            return words;
        }
    }

    public static IdeLine Of(string head, string words, uint key = 0, uint flags = 0, uint colour = 0, uint swatch = 0) => new()
    {
        Head = IdeGameRow.Words.Of(IdeRowsBuilder.Plain(head)),
        Words = Words128.Of(IdeRowsBuilder.Plain(words)),
        Key = key,
        Flags = flags,
        Colour = colour,
        Swatch = swatch,
    };
}

/// <summary>
/// A panel of the IDE's world that shows lines under a few words (<c>ide.output</c>, <c>ide.perf</c>), across the bridge:
/// the lines, numbered and sent again each frame until the world acknowledges that number, and back whether the panel is
/// in front. <paramref name="name"/> starts the panel's inboxes and outbox (<c>…At</c>, <c>…Text</c>, <c>…Lines</c>, <c>…Ack</c>).
/// </summary>
internal sealed class IdeLinesLink(string name)
{
    private const int MostLines = 512;

    private readonly InboxId<IdeDockRow> _at = new(name + "At");
    private readonly InboxId<IdeDockRow> _textInbox = new(name + "Text");
    private readonly InboxId<IdeLine> _linesInbox = new(name + "Lines");
    private readonly OutboxId<uint> _ackOutbox = new(name + "Ack");
    private IdeLine[] _lines = [];
    private string _words = "";
    private uint _number, _ack;

    /// <summary>Whether the panel's tab is in front.</summary>
    public bool Shows { get; private set; }

    /// <summary>The panel's own flags, and its other per-frame values.</summary>
    public uint Flags { get; set; }
    public (uint X, uint Y, uint Z, uint W) More { get; set; }

    public void Show(string words, IReadOnlyList<IdeLine> lines)
    {
        _words = IdeRowsBuilder.Plain(words);
        IdeLine[] now = [.. lines];
        if (now.Length > MostLines)
            now = now[..MostLines];
        if (!IdeRowsBuilder.Same(now, _lines))
            (_lines, _number) = (now, _number + 1);
    }

    /// <summary>The world was made again: the lines are sent anew.</summary>
    public void Restart() => _ack = 0;

    public void Read(IGpuBridge bridge)
    {
        if (bridge.ReadOutbox(_ackOutbox) is { Length: >= 2 } ack)
            (_ack, Shows) = (ack[0], ack[1] != 0);
    }

    public void Send(IGpuBridge bridge)
    {
        Span<IdeDockRow> at = bridge.WriteInbox(_at, 2);
        at[0] = new IdeDockRow(_number, (uint)_lines.Length, (uint)Math.Min(_words.Length, IdeLine.Words128.Most), Flags);
        at[1] = new IdeDockRow(More.X, More.Y, More.Z, More.W);
        IdeLine.Words128 words = IdeLine.Words128.Of(_words);
        ((ReadOnlySpan<uint>)words).CopyTo(MemoryMarshal.Cast<IdeDockRow, uint>(bridge.WriteInbox(_textInbox, 8)));
        if (_ack != _number + 1)
            _lines.CopyTo(bridge.WriteInbox(_linesInbox, _lines.Length));
    }
}
