using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What the WORLD panel wants listed of the game's world (<c>ide.world</c>'s <c>ideWorldWant</c>): where its page starts, the open branches, the filter, the archetype kept to, the selected entity (id + 1), and whether its table of archetypes shows.</summary>
internal sealed record WorldWant(uint First, uint[] Open, string Filter, uint Archetype, uint Selected, bool Table);

/// <summary>
/// The WORLD panel's channels on the IDE's world (<c>Assets/Shaders/Spine/ide/world.xs</c>): what it wants listed comes
/// back each frame in a few words, its open branches only when one opened or folded (a list read back once,
/// <see cref="IGpuBridge.AskBuffer"/>); the page and the archetypes go out when they are new, until it says it took them.
/// </summary>
internal sealed class IdeWorldTree
{
    private static readonly InboxId<IdeFileRow> RowsInbox = new("ideEntities");
    private static readonly InboxId<uint> OpenInbox = new("ideEntitiesOpen");
    private static readonly InboxId<IdeFileRow> ArchetypesInbox = new("ideArchetypes");
    private static readonly InboxId<IdeFilesAt> AtInbox = new("ideEntitiesAt");
    private static readonly OutboxId<uint> WantOutbox = new("ideWorldWant");
    private const string OpensList = "ide_world_opens__keys";
    private const int WantWords = 24, FilterAt = 8, FilterWords = 12, FoldsAt = 20;

    private uint _heard, _archetypesHeard, _folds;
    private uint[] _open = [];
    private bool _asking;
    private uint _number, _archetypesNumber;
    private SpineListing? _page;
    private IdeFileRow[] _rows = [], _archetypes = [];
    private uint _asked;
    private bool _kept;

    /// <summary>Whether the panel shows (its tab in front): the game's world is listed only then.</summary>
    public bool Shows { get; private set; }

    /// <summary>What the panel wants; it stands still while its open branches are on their way.</summary>
    public WorldWant Want { get; private set; } = new(0, [], "", 0, 0, false);

    /// <summary>Whether the world took the last page sent, and <see cref="Want"/> has the branches it opened by it.</summary>
    public bool Taken => _heard == _number + 1 && !_asking;

    /// <summary>Whether the panel shows a Spine world's listing.</summary>
    public bool Listed => _page is not null;

    /// <summary>A new page (<paramref name="page"/>; null: there is no Spine world), its rows, the key it was asked about, and whether it is kept to an archetype.</summary>
    public void Show(SpineListing? page, IdeFileRow[] rows, uint asked, bool kept) =>
        (_page, _rows, _asked, _kept, _number) = (page, rows, asked, kept, _number + 1);

    /// <summary>New rows of the table of archetypes.</summary>
    public void ShowArchetypes(IdeFileRow[] rows) => (_archetypes, _archetypesNumber) = (rows, _archetypesNumber + 1);

    /// <summary>A new plan runs: it has heard nothing.</summary>
    public void Restart() => (_heard, _archetypesHeard, _folds, _open, _asking) = (0, 0, 0, [], false);

    /// <summary>Takes in what the world's finished frames said.</summary>
    public void Read(IGpuBridge bridge)
    {
        ReadOnlySpan<uint> words = bridge.ReadOutbox(WantOutbox);
        if (words.Length < WantWords)
            return;
        (_heard, _archetypesHeard, Shows) = (words[0], words[1], words[2] != 0);
        if (bridge.TakeBuffer(OpensList) is { } bytes)
        {
            ReadOnlySpan<uint> keys = MemoryMarshal.Cast<byte, uint>(bytes);
            (_folds, _open, _asking) = (keys[0], keys.Slice(2, (int)Math.Min(keys[1], (uint)keys.Length - 2)).ToArray(), false);
        }
        if (words[FoldsAt] != _folds)
        {
            if (!_asking)
                bridge.AskBuffer(OpensList);
            _asking = true;
            return;
        }
        Span<char> filter = stackalloc char[(int)Math.Min(words[7], FilterWords * 4)];
        for (int i = 0; i < filter.Length; i++)
            filter[i] = (char)((words[FilterAt + (i >> 2)] >> ((i & 3) * 8)) & 0xFF);
        bool same = Want.First == words[4] && Want.Selected == words[5] && Want.Archetype == words[6] && Want.Table == (words[3] != 0)
            && ReferenceEquals(Want.Open, _open) && filter.SequenceEqual(Want.Filter);
        if (!same)
            Want = new WorldWant(words[4], _open, filter.SequenceEqual(Want.Filter) ? Want.Filter : filter.ToString(), words[6], words[5], words[3] != 0);
    }

    /// <summary>Before the world's frame: the page's head, and the rows it hasn't taken yet.</summary>
    public void Send(IGpuBridge bridge)
    {
        Span<IdeFilesAt> at = bridge.WriteInbox(AtInbox, 3);
        IReadOnlyList<uint> parents = _page?.Parents ?? [];
        at[0] = new IdeFilesAt(_number, (uint)_rows.Length, (uint)(_page?.Total ?? 0), _page is null ? 0u : _kept ? 3u : 1u);
        at[1] = new IdeFilesAt(_page?.First ?? 0, (uint)(_page?.Shown ?? 0), _asked, _page?.Selected is { } place ? place + 1 : 0);
        at[2] = new IdeFilesAt(_archetypesNumber, (uint)_archetypes.Length, (uint)(_page?.Archetypes ?? 0), (uint)parents.Count);
        if (!Taken)
        {
            _rows.CopyTo(bridge.WriteInbox(RowsInbox, _rows.Length));
            Span<uint> open = bridge.WriteInbox(OpenInbox, parents.Count);
            for (int i = 0; i < parents.Count; i++)
                open[i] = parents[i];
        }
        if (_archetypesHeard != _archetypesNumber + 1)
            _archetypes.CopyTo(bridge.WriteInbox(ArchetypesInbox, _archetypes.Length));
    }
}
