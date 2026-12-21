using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What a request from the code panel asks for: its verb in <c>ide/events.xs</c> (ShowCodeTab…CloseCodeView).</summary>
internal enum IdeCodeRequestKind : uint { ShowTab = 64, CloseTab, Split, CloseView }

/// <summary>A request from the code panel: its kind, the view, and the tab (0 for Split and CloseView).</summary>
internal readonly record struct IdeCodeRequest(IdeCodeRequestKind Kind, int View, int Tab)
{
    /// <summary>Reads the verb and what with (view &lt;&lt; 8 | tab) of an <c>ideRequests</c> row. Null if the verb isn't the code panel's.</summary>
    public static IdeCodeRequest? FromRow(uint verb, uint with) =>
        verb is >= (uint)IdeCodeRequestKind.ShowTab and <= (uint)IdeCodeRequestKind.CloseView
            ? new IdeCodeRequest((IdeCodeRequestKind)verb, (int)(with >> 8), (int)(with & 255)) : null;
}

/// <summary>A tab: its file name without folders, whether it is selected, and whether the file has unsaved changes.</summary>
internal readonly record struct IdeCodeTab(string Name, bool Selected, bool Dirty);

/// <summary>
/// A view's tab strip: whether it is the only view, whether it can be split or closed, the note about the open file, and the
/// tabs in order. The world decides which parts are visible.
/// </summary>
internal readonly record struct IdeCodeStrip(bool OnlyView, bool CanSplit, bool CanClose, string Note, IReadOnlyList<IdeCodeTab> Tabs);

/// <summary>
/// Sends the code panel's tab strips and status bar to the IDE's frame-list world every frame (<c>ide/code_tabs.xs</c>,
/// <c>ide/code_status.xs</c>). The world sends clicks back as requests on <c>ideRequests</c>
/// (<see cref="IdeCodeRequest.FromRow"/>).
/// </summary>
internal sealed class IdeCodeChromeLink
{
    /// <summary>Must match MaxCodeViews, MaxCodeTabs and the row layouts in <c>ide.code_tabs</c>.</summary>
    public const int Views = 2, MaxTabs = 16;
    /// <summary>Must match <c>CodeTabStrip</c>'s height in <c>ide/code_prefabs.xs</c>.</summary>
    public const float StripHeight = 32;
    private const int StripRows = 5, TabRows = 3, NoteChars = 64, NameChars = 32, StatusChars = 128;
    private const uint Visible = 1, OnlyView = 2, CanSplit = 4, CanClose = 8, Selected = 1, Dirty = 2;

    private static readonly InboxId<IdeDockRow> StripsInbox = new("ideCodeStrips");
    private static readonly InboxId<IdeDockRow> TabsInbox = new("ideCodeTabs");
    private static readonly InboxId<IdeDockRow> StatusInbox = new("ideCodeStatus");

    private readonly IdeDockRow[] _strips = new IdeDockRow[Views * StripRows];
    private readonly IdeDockRow[] _tabs = new IdeDockRow[Views * MaxTabs * TabRows];
    private readonly IdeDockRow[] _status = new IdeDockRow[1 + StatusChars / 16];

    /// <summary>Sets the views' tab strips, left to right. Views without a strip are hidden, and tabs past <see cref="MaxTabs"/> aren't shown.</summary>
    public void SetStrips(IReadOnlyList<IdeCodeStrip> strips)
    {
        Array.Clear(_strips);
        Array.Clear(_tabs);
        for (int v = 0; v < Math.Min(strips.Count, Views); v++)
        {
            IdeCodeStrip strip = strips[v];
            int tabs = Math.Min(strip.Tabs.Count, MaxTabs);
            string note = IdeRowsBuilder.Plain(strip.Note);
            uint flags = Visible | (strip.OnlyView ? OnlyView : 0) | (strip.CanSplit ? CanSplit : 0) | (strip.CanClose ? CanClose : 0);
            _strips[v * StripRows] = new IdeDockRow(flags, (uint)tabs, (uint)Math.Min(note.Length, NoteChars), 0);
            Pack(note, _strips.AsSpan(v * StripRows + 1, StripRows - 1));
            for (int t = 0; t < tabs; t++)
            {
                IdeCodeTab tab = strip.Tabs[t];
                string name = IdeRowsBuilder.Plain(tab.Name);
                int at = (v * MaxTabs + t) * TabRows;
                _tabs[at] = new IdeDockRow((tab.Selected ? Selected : 0) | (tab.Dirty ? Dirty : 0), (uint)Math.Min(name.Length, NameChars), 0, 0);
                Pack(name, _tabs.AsSpan(at + 1, TabRows - 1));
            }
        }
    }

    /// <summary>Sets the status bar: the compile status, its colour, and the caret's line and column (from 0).</summary>
    public void SetStatus(string text, Color colour, int line, int column)
    {
        string plain = IdeRowsBuilder.Plain(text);
        _status[0] = new IdeDockRow((uint)Math.Min(plain.Length, StatusChars), IdeRowsBuilder.Packed(colour), (uint)line + 1, (uint)column + 1);
        Pack(plain, _status.AsSpan(1));
    }

    public void Send(IGpuBridge bridge)
    {
        _strips.CopyTo(bridge.WriteInbox(StripsInbox, _strips.Length));
        _tabs.CopyTo(bridge.WriteInbox(TabsInbox, _tabs.Length));
        _status.CopyTo(bridge.WriteInbox(StatusInbox, _status.Length));
    }

    /// <summary>The rows that Send writes, for tests.</summary>
    public (IdeDockRow[] Strips, IdeDockRow[] Tabs, IdeDockRow[] Status) Rows => (_strips, _tabs, _status);

    /// <summary>Packs text four characters per uint, low byte first. Text that doesn't fit is cut.</summary>
    private static void Pack(string text, Span<IdeDockRow> rows)
    {
        Span<uint> words = MemoryMarshal.Cast<IdeDockRow, uint>(rows);
        words.Clear();
        for (int i = 0; i < Math.Min(text.Length, words.Length * 4); i++)
            words[i >> 2] |= (uint)(text[i] is >= ' ' and <= '~' ? text[i] : '?') << ((i & 3) * 8);
    }
}
