using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary><c>ide/events.xs</c>' <c>Verb</c>, in its order: what an ask of the code's chrome wants done.</summary>
internal enum IdeCodeVerb : uint { ShowTab, CloseTab, Split, CloseView }

/// <summary>An ask of the code's chrome: its verb, the view it is on, and the tab (0 for SPLIT and CLOSE).</summary>
internal readonly record struct IdeCodeAsk(IdeCodeVerb Verb, int View, int Tab)
{
    /// <summary>An <c>ideRequests</c> row's verb and what-with (the view &lt;&lt; 8 | the tab); null for a verb that isn't the chrome's.</summary>
    public static IdeCodeAsk? Of(uint verb, uint with) =>
        verb <= (uint)IdeCodeVerb.CloseView ? new IdeCodeAsk((IdeCodeVerb)verb, (int)(with >> 8), (int)(with & 255)) : null;
}

/// <summary>A tab as the host sends it: its text's name (no folders), whether it is the one shown, whether it has unsaved changes.</summary>
internal readonly record struct IdeCodeTab(string Name, bool Picked, bool Dirty);

/// <summary>
/// A view's strip as the host sends it: whether the view is the session's only one, whether there is room for another,
/// whether it can close, the note on its shown text, and its tabs in order. What of it shows is the world's to decide.
/// </summary>
internal readonly record struct IdeCodeStrip(bool Alone, bool Splits, bool Closes, string Note, IReadOnlyList<IdeCodeTab> Tabs);

/// <summary>
/// The code's chrome across the bridge, for the IDE's world written in frame lists (<c>ide/code_tabs.xs</c>,
/// <c>ide/code_status.xs</c>): each view's strip and tabs, and the status bar's words, colour and caret, sent every
/// frame. What comes back is asks on <c>ideRequests</c> (<see cref="IdeCodeAsk.Of"/>), which the host carries out on its
/// texts as a tab press, its cross, SPLIT or CLOSE did on the CPU strip.
/// </summary>
internal sealed class IdeCodeChromeLink
{
    /// <summary><c>ide.code_tabs</c>' CodeViews and CodeMostTabs; the rows a strip and a tab take; the characters each holds.</summary>
    public const int Views = 2, MostTabs = 16;
    private const int StripRows = 5, TabRows = 3, NoteChars = 64, NameChars = 32, StatusChars = 128;
    private const uint Shows = 1, Alone = 2, Splits = 4, Closes = 8, Picked = 1, Dirty = 2;

    private static readonly InboxId<IdeDockRow> StripsInbox = new("ideCodeStrips");
    private static readonly InboxId<IdeDockRow> TabsInbox = new("ideCodeTabs");
    private static readonly InboxId<IdeDockRow> StatusInbox = new("ideCodeStatus");

    private readonly IdeDockRow[] _strips = new IdeDockRow[Views * StripRows];
    private readonly IdeDockRow[] _tabs = new IdeDockRow[Views * MostTabs * TabRows];
    private readonly IdeDockRow[] _status = new IdeDockRow[1 + StatusChars / 16];

    /// <summary>The views' strips, left to right; a view past them is hidden. Tabs past <see cref="MostTabs"/> aren't shown.</summary>
    public void Show(IReadOnlyList<IdeCodeStrip> strips)
    {
        Array.Clear(_strips);
        Array.Clear(_tabs);
        for (int v = 0; v < Math.Min(strips.Count, Views); v++)
        {
            IdeCodeStrip strip = strips[v];
            int tabs = Math.Min(strip.Tabs.Count, MostTabs);
            string note = IdeRowsBuilder.Plain(strip.Note);
            uint flags = Shows | (strip.Alone ? Alone : 0) | (strip.Splits ? Splits : 0) | (strip.Closes ? Closes : 0);
            _strips[v * StripRows] = new IdeDockRow(flags, (uint)tabs, (uint)Math.Min(note.Length, NoteChars), 0);
            Pack(note, _strips.AsSpan(v * StripRows + 1, StripRows - 1));
            for (int t = 0; t < tabs; t++)
            {
                IdeCodeTab tab = strip.Tabs[t];
                string name = IdeRowsBuilder.Plain(tab.Name);
                int at = (v * MostTabs + t) * TabRows;
                _tabs[at] = new IdeDockRow((tab.Picked ? Picked : 0) | (tab.Dirty ? Dirty : 0), (uint)Math.Min(name.Length, NameChars), 0, 0);
                Pack(name, _tabs.AsSpan(at + 1, TabRows - 1));
            }
        }
    }

    /// <summary>The status bar: the compile's words in their colour, and the caret's line and column (from 0).</summary>
    public void Status(string words, Color colour, int line, int column)
    {
        string plain = IdeRowsBuilder.Plain(words);
        _status[0] = new IdeDockRow((uint)Math.Min(plain.Length, StatusChars), IdeRowsBuilder.Packed(colour), (uint)line + 1, (uint)column + 1);
        Pack(plain, _status.AsSpan(1));
    }

    public void Send(IGpuBridge bridge)
    {
        _strips.CopyTo(bridge.WriteInbox(StripsInbox, _strips.Length));
        _tabs.CopyTo(bridge.WriteInbox(TabsInbox, _tabs.Length));
        _status.CopyTo(bridge.WriteInbox(StatusInbox, _status.Length));
    }

    /// <summary>The rows as sent, for a check: the strips', the tabs', the status bar's.</summary>
    public (IdeDockRow[] Strips, IdeDockRow[] Tabs, IdeDockRow[] Status) Rows => (_strips, _tabs, _status);

    /// <summary>Characters four a uint, low byte first, sixteen a row; cut at the rows' end.</summary>
    private static void Pack(string text, Span<IdeDockRow> rows)
    {
        Span<uint> words = MemoryMarshal.Cast<IdeDockRow, uint>(rows);
        words.Clear();
        for (int i = 0; i < Math.Min(text.Length, words.Length * 4); i++)
            words[i >> 2] |= (uint)(text[i] is >= ' ' and <= '~' ? text[i] : '?') << ((i & 3) * 8);
    }
}
