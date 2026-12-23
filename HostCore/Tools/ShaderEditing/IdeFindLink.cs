using System;
using System.Collections.Generic;
using Xanadu.GpuBridge;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// FIND's row under the game and HISTORY's list in INSPECT (<c>ide.find</c>), across the bridge: what the row says and which
/// of its buttons are on, the list's lines, and back the condition as typed.
/// </summary>
internal sealed class IdeFindLink
{
    /// <summary>A search runs; BREAK WHEN waits; the words are a problem; a world runs that can be searched; HISTORY shows; it goes further back.</summary>
    public const uint Busy = 1, Armed = 2, Bad = 4, Usable = 8, History = 16, More = 32;

    /// <summary>The words go to the world in this many labels of 64 characters.</summary>
    private const int Pieces = 4, PieceChars = 64;

    private static readonly InboxId<uint> AtInbox = new("ideFindAt");
    private static readonly InboxId<uint> WordsInbox = new("ideFindWords");
    private static readonly OutboxId<uint> TypedOutbox = new("ideFindTyped");
    private uint[] _words = [];
    private uint _flags;

    /// <summary>HISTORY's lines.</summary>
    public IdeLinesLink Lines { get; } = new("ideHistory");

    /// <summary>The condition as it stands in the field.</summary>
    public string Condition { get; private set; } = "";

    public void Show(string words, uint flags) => (_words, _flags) = (Packed(words), flags);

    public void Read(IGpuBridge bridge)
    {
        Lines.Read(bridge);
        if (bridge.ReadOutbox(TypedOutbox) is not { Length: >= PieceChars / 4 } typed)
            return;
        Span<char> text = stackalloc char[PieceChars];
        int count = 0;
        while (count < PieceChars && (char)((typed[count >> 2] >> ((count & 3) * 8)) & 0xFF) is not '\0' and var c)
            text[count++] = c;
        if (!text[..count].SequenceEqual(Condition))
            Condition = new string(text[..count]);
    }

    public void Send(IGpuBridge bridge)
    {
        Lines.Send(bridge);
        bridge.WriteInbox(AtInbox, 1)[0] = _flags;
        _words.CopyTo(bridge.WriteInbox(WordsInbox, _words.Length));
    }

    /// <summary><paramref name="text"/> cut at spaces into the labels' lines, four characters a uint, low byte first.</summary>
    private static uint[] Packed(string text)
    {
        uint[] words = new uint[Pieces * PieceChars / 4];
        IReadOnlyList<string> lines = Wrapped(IdeRowsBuilder.Plain(text), PieceChars);
        for (int l = 0; l < Math.Min(lines.Count, Pieces); l++)
            for (int i = 0; i < lines[l].Length; i++)
                words[(l * PieceChars + i) >> 2] |= (uint)(lines[l][i] is >= ' ' and <= '~' ? lines[l][i] : '?') << ((i & 3) * 8);
        return words;
    }

    /// <summary><paramref name="text"/> in lines of at most <paramref name="most"/> characters, cut at a space where there is one.</summary>
    public static IReadOnlyList<string> Wrapped(string text, int most)
    {
        List<string> lines = [];
        while (text.Length > most)
        {
            int space = text.LastIndexOf(' ', most);
            int at = space > 0 ? space : most;
            lines.Add(text[..at]);
            text = text[at..].TrimStart();
        }
        lines.Add(text);
        return lines;
    }
}
