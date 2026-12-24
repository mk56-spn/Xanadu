using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The world's entities listed for the IDE's WORLD tree (Docs/engine.md step 7), in the IDE's builds only, as the pick is
/// (<see cref="SpinePick"/>): reading the world back to show it, never part of the game. The host asks by sending the
/// <see cref="Request"/> inbox (<see cref="SpineWorldRequest"/>: which branches are open, the filter, the archetype, where the
/// page starts); a frame without it doesn't record the steps at all, so a panel nobody looks at costs nothing. In a frame
/// with it the GPU works out the whole tree's order (<see cref="SpineWorldListCode"/>) and writes one page of it
/// (<see cref="PageRows"/> rows) to the <see cref="Page"/> list, and on request the archetypes holding entities to
/// <see cref="Archetypes"/>; the host asks those lists back for that one frame (<c>IGpuBridge.RequestBuffer</c>) and
/// <see cref="Read"/> and <see cref="ReadArchetypes"/> turn their words into names. However many entities there are, a
/// page is the same size.
/// </summary>
public static class SpineWorldList
{
    /// <summary>The host-&gt;GPU channel: a frame's ask, as <c>uint</c> words.</summary>
    public const string Request = "spineWorldRequest";

    /// <summary>The lists that answer, by the names the bridge asks them back by.</summary>
    public const string Page = $"{Prefix}begin__page", Archetypes = $"{Prefix}begin__arches";

    /// <summary>The rows a page holds at most: the tree shows up to 64, the rest is room to scroll before the next page.</summary>
    public const int PageRows = 128;

    /// <summary>The archetypes listed at most, the open branches sent at most, and the parents of a revealed pick sent back.</summary>
    public const int MostArchetypes = 256, MostOpen = 2048, MostParents = 64;

    /// <summary>Every generated step starts so, and so do their lists.</summary>
    internal const string Prefix = "spine_world_list_";

    /// <summary>A listed key: the words of a bit a kind, as many as the most kinds take, then its prefab's number.</summary>
    internal const int KindWords = 8, KeyWords = KindWords + 1, GroupThreads = 256;

    /// <summary>A term: its digits, how many there are, where its marks are among the request's words and how many, then the kinds it names.</summary>
    internal const int RequestTerms = 8, MostTerms = 4, TermWords = 4 + KindWords, RequestOpens = RequestTerms + MostTerms * TermWords;
    internal const int Head = 16, RowsAt = Head + MostParents, RowWords = 4 + KeyWords, PageWords = RowsAt + PageRows * RowWords;
    internal const int ArchWords = 2 + KeyWords;

    /// <summary>A row's flags: it has children, it is open, the filter holds it itself (not only something under it).</summary>
    internal const uint RowBranch = 1, RowOpen = 2, RowHeld = 4;

    /// <summary>Whether a filter term is digits that must start the id (<c>#12</c>), not be anywhere in it (<c>12</c>).</summary>
    internal const uint TermStarts = 256;

    /// <summary><paramref name="ir"/> with the list's inbox, lists and steps, last of the frame.</summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        if (ir.Inboxes.Any(i => i.Name == Request))
            return ir;
        SpineLocalList List(string name, long words, SpineRowsPerIds? perIds = null) =>
            new($"{Prefix}begin", name, "uint", words.ToString(CultureInfo.InvariantCulture)) { PerIds = perIds };
        var wordAnId = new SpineRowsPerIds(1, 1);
        List<SpineLocalList> lists =
        [
            List("page", PageWords),
            List("arches", MostArchetypes * ArchWords),
            List("marks", 0, wordAnId),
            List("bases", 0, wordAnId),
            List("sizes", 0, wordAnId),
            List("blocks", SpineWorldListCode.StateWords, new SpineRowsPerIds(GroupThreads, SpineWorldListCode.BlockLists)),
        ];
        var systems = new List<SpineDoll1System>(ir.Doll1Systems);
        string? before = null;
        foreach ((string phase, bool everyId) in SpineWorldListCode.Phases)
        {
            systems.Add(new SpineDoll1System(Prefix + phase, IsPublic: false, new GroupsDomain(everyId ? "0" : "1", GroupThreads.ToString()),
                before is null ? [] : [before], [], [], null, null, null, SpineWorldListCode.Call(phase), [], before is null ? lists : [], 0, "spine-world-list")
            { Prewritten = everyId });
            before = Prefix + phase;
        }
        return ir with { Inboxes = [.. ir.Inboxes, new SpineInbox(Request, "uint", null)], Doll1Systems = systems };
    }

    /// <summary>Whether <paramref name="name"/> is the list's inbox or one of its lists: not the author's, and nothing to keep in a snapshot.</summary>
    public static bool Owns(string name) => name == Request || IsStep(name);

    /// <summary>Whether <paramref name="step"/> is one of the list's steps: the IDE's, not the program's, and recorded only in a frame that is asked.</summary>
    public static bool IsStep(string step) => step.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="plan"/> lists its world (the IDE's builds).</summary>
    public static bool In(SpinePlan plan) => plan.Inboxes.Any(i => i.Name == Request);

    /// <summary>The <see cref="Request"/> inbox's words for <paramref name="request"/>, its filter's words turned into the kinds and prefabs they name.</summary>
    public static uint[] Words(SpinePlan plan, SpineWorldRequest request)
    {
        int opens = Math.Min(request.Open.Length, MostOpen);
        List<Term> terms = Terms(plan, request.Filter);
        uint[] words = new uint[RequestOpens + 1 + opens + terms.Sum(t => t.Marks.Count)];
        (words[0], words[1], words[2], words[3], words[4], words[5]) =
            (request.Number, request.First, request.Selected, request.Reveal, request.Archetype, request.ListArchetypes ? 1u : 0u);
        words[6] = (uint)terms.Count;
        words[RequestOpens] = (uint)opens;
        request.Open.Span[..opens].CopyTo(words.AsSpan(RequestOpens + 1));
        int marks = RequestOpens + 1 + opens;
        for (int t = 0; t < terms.Count; t++)
        {
            Term term = terms[t];
            int at = RequestTerms + t * TermWords;
            (words[at], words[at + 1], words[at + 2], words[at + 3]) = (term.Digits, term.Length, (uint)marks, (uint)term.Marks.Count);
            term.Kinds.CopyTo(words, at + 4);
            term.Marks.CopyTo(words, marks);
            marks += term.Marks.Count;
        }

        return words;
    }

    private sealed record Term(uint Digits, uint Length, uint[] Kinds, List<uint> Marks);

    /// <summary>
    /// The filter's words, each of which an entity has to hold: digits are looked for in its id (<c>#12</c>: the id starts
    /// so), anything in the names of its components, its tags and the prefabs it was made from.
    /// </summary>
    private static List<Term> Terms(SpinePlan plan, string filter)
    {
        var terms = new List<Term>();
        foreach (string word in filter.Split([' ', ',', '[', ']'], StringSplitOptions.RemoveEmptyEntries).Take(MostTerms))
        {
            if (word == "#")
                continue;
            (uint value, uint length) = (0, 0);
            string digits = word.TrimStart('#');
            if (digits.Length is > 0 and < 9 && uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value))
                length = (uint)digits.Length | (word[0] == '#' ? TermStarts : 0);
            uint[] kinds = new uint[KindWords];
            foreach (int kind in plan.Components.Where(c => Shown(c.Name) && Holds(c.Name)).Select(c => c.Kind).Concat(plan.Tags.Where(t => Holds(t.Name)).Select(t => t.Kind)))
                kinds[kind >> 5] |= 1u << (kind & 31);
            terms.Add(new Term(value, length, kinds, SpineKinds.Apart(plan.Prefabs.Where(p => Holds(p.Name)).Select(p => p.Mark))));

            bool Holds(string name) => name.Contains(word, StringComparison.OrdinalIgnoreCase);
        }
        return terms;
    }

    private static bool Shown(string component) => !component.StartsWith('_');

    /// <summary>The page in <paramref name="words"/> when it answers ask <paramref name="request"/>; null when the words answer another.</summary>
    public static SpineListing? Read(SpinePlan plan, ReadOnlySpan<uint> words, uint request)
    {
        if (words.Length < PageWords || words[0] != request)
            return null;
        int count = (int)Math.Min(words[4], PageRows);
        var listed = new List<SpineListed>(count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<uint> row = words.Slice(RowsAt + i * RowWords, RowWords);
            (string[] components, string[] tags, string[] prefabs) = Names(plan, row[4..]);
            uint flags = row[3];
            listed.Add(new SpineListed(row[0] - 1, row[1] == 0 ? null : row[1] - 1, (int)row[2],
                (flags & RowBranch) != 0, (flags & RowOpen) != 0, (flags & RowHeld) != 0, components, tags) { Prefabs = prefabs });
        }
        return new SpineListing(listed, (int)words[1], (int)words[2], words[3], words[5] == 0 ? null : words[5] - 1, words[8],
            words.Slice(Head, (int)Math.Min(words[9], MostParents)).ToArray(), (int)words[6]);
    }

    /// <summary>The archetypes holding entities in <paramref name="words"/>, the fullest first, of the page that said how many (<paramref name="count"/>).</summary>
    public static List<SpineArchetypeListed> ReadArchetypes(SpinePlan plan, ReadOnlySpan<uint> words, int count)
    {
        var listed = new List<SpineArchetypeListed>();
        for (int i = 0; i < Math.Min(Math.Min(count, MostArchetypes), words.Length / ArchWords); i++)
        {
            ReadOnlySpan<uint> row = words.Slice(i * ArchWords, ArchWords);
            (string[] components, string[] tags, string[] prefabs) = Names(plan, row[2..]);
            listed.Add(new SpineArchetypeListed(row[0], (int)row[1], components, tags) { Prefabs = prefabs });
        }
        listed.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count) : a.Key.CompareTo(b.Key));
        return listed;
    }

    private static (string[] Components, string[] Tags, string[] Prefabs) Names(SpinePlan plan, ReadOnlySpan<uint> key)
    {
        uint[] kinds = key[..KeyWords].ToArray();
        bool Has(int kind) => ((kinds[kind >> 5] >> (kind & 31)) & 1) != 0;
        return ([.. plan.Components.Where(c => Has(c.Kind) && Shown(c.Name)).OrderBy(c => c.Kind).Select(c => c.Name)],
            [.. plan.Tags.Where(t => Has(t.Kind)).Select(t => t.Name)],
            [.. SpinePrefabSlot.Chain(plan.Prefabs, kinds[KindWords]).Select(p => p.Name)]);
    }
}

/// <summary>What the WORLD tree asks of a frame (<see cref="SpineWorldList"/>).</summary>
/// <param name="Number">The ask's number, which its answer carries; never 0.</param>
/// <param name="First">The place the page starts at, among the rows that show.</param>
/// <param name="Open">The open branches, by entity id + 1.</param>
/// <param name="Filter">What is typed into the filter; while there is any, the entities holding it and those above them show.</param>
/// <param name="Archetype">The archetype to keep to (<see cref="SpineArchetypeListed.Key"/>), with those above its entities; 0 for every one.</param>
/// <param name="Selected">The entity (id + 1) whose place is asked; 0 for none.</param>
/// <param name="Reveal">The entity (id + 1) to open the parents of and turn the page to; 0 for none.</param>
/// <param name="ListArchetypes">Whether the archetypes are listed too.</param>
public sealed record SpineWorldRequest(uint Number, uint First, ReadOnlyMemory<uint> Open, string Filter = "", uint Archetype = 0,
    uint Selected = 0, uint Reveal = 0, bool ListArchetypes = false);

/// <summary>An entity on a page: its id, its tree parent's place (null at the top), how deep it sits, whether it has children, is open and holds the filter itself, what it has.</summary>
public sealed record SpineListed(uint Id, uint? Parent, int Depth, bool Branch, bool Open, bool Held, IReadOnlyList<string> Components, IReadOnlyList<string> Tags)
{
    /// <summary>The prefab it was made from, then those that is built on; empty for none.</summary>
    public IReadOnlyList<string> Prefabs { get; init; } = [];
}

/// <summary>An archetype holding entities: a key that stays the same across runs (a hash of its kinds), how many, what they have.</summary>
public sealed record SpineArchetypeListed(uint Key, int Count, IReadOnlyList<string> Components, IReadOnlyList<string> Tags)
{
    /// <summary>The prefab it was made from, then those that is built on; empty for none.</summary>
    public IReadOnlyList<string> Prefabs { get; init; } = [];
}

/// <summary>
/// A page of the world's tree: its rows from place <paramref name="First"/> on, how many entities are alive
/// (<paramref name="Total"/>) and how many show, the selected entity's place (null: it doesn't show), the entity revealed
/// (id + 1) and its parents, nearest first, and how many archetypes hold entities.
/// </summary>
public sealed record SpineListing(IReadOnlyList<SpineListed> Entities, int Total, int Shown, uint First, uint? Selected,
    uint Revealed, IReadOnlyList<uint> Parents, int Archetypes);
