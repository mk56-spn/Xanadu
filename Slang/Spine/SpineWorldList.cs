using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The world's entities listed for the IDE's WORLD tree (Docs/engine.md step 7), in the IDE's builds only, as the pick is
/// (<see cref="SpinePick"/>): reading the world back to show it, never part of the game. While the host sets
/// <see cref="Ask"/> to a number (not 0), a frame runs two generated steps: one thread clears the <see cref="Rows"/>
/// outbox and stamps it with the number, then a thread an entity id writes each living entity's row (its id, its tree
/// parent and place among its siblings, its archetype) at the next free place, and its archetype's key (which components
/// and tags it has) into the outbox's table. <see cref="Read"/> turns the words back into <see cref="SpineListed"/>s.
/// </summary>
public static class SpineWorldList
{
    public const string Ask = "spineWorldAsk";
    public const string Rows = "spineWorldRows";

    /// <summary>The most entities listed; past them only <see cref="SpineListing.Total"/> counts them.</summary>
    public const int MostRows = 4096;

    private const string Clear = "spine_world_list_clear", List = "spine_world_list";
    private const int Head = 4, MostArches = 256, MostKeyWords = 8, RowWords = 4;
    private const int Table = Head, RowsAt = Table + MostArches * MostKeyWords;
    private const int Words = RowsAt + MostRows * RowWords;

    /// <summary><paramref name="ir"/> with the list's scalar, outbox and its two steps, last of the frame.</summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        if (ir.Outboxes.Any(o => o.Name == Rows))
            return ir;
        string when = $"{Ask} != 0u";
        int groups = (ir.WorldEntities + 255) / 256;
        return ir with
        {
            Uniforms = [.. ir.Uniforms, new SpineUniform(Ask, "uint", "")],
            Outboxes = [.. ir.Outboxes, new SpineOutbox(Rows, "uint", Words.ToString(), false)],
            Doll1Systems =
            [
                .. ir.Doll1Systems,
                new SpineDoll1System(Clear, IsPublic: false, new OnceDomain(), [], [], [], null, when, null,
                    "_spineWorldListClear();", [], [], 0, "spine-world-list"),
                new SpineDoll1System(List, IsPublic: false, new GroupsDomain(groups.ToString(), "256"), [Clear], [], [], null, when, null,
                    "_spineWorldListRow(_tid.x);", [], [], 0, "spine-world-list"),
            ],
        };
    }

    /// <summary>Whether <paramref name="name"/> is the list's scalar or outbox, not the author's to tune.</summary>
    public static bool Owns(string name) => name is Ask or Rows;

    /// <summary>Whether <paramref name="step"/> is one of the list's steps: the IDE's, not the program's.</summary>
    internal static bool IsStep(string step) => step is Clear or List;

    /// <summary>Whether <paramref name="plan"/> lists its world (the IDE's builds).</summary>
    public static bool In(SpinePlan plan) => plan.Outboxes.Any(o => o.Name == Rows);

    /// <summary>The two steps' bodies, in the plan module (it reads every kind); empty in a plan without the list.</summary>
    internal static string Header(SpineSlots slots) => !slots.Outboxes.Any(o => o.Name == Rows) ? "" : $$"""
        void _spineWorldListClear()
        {
            uint* o = _spineOutbox_{{Rows}}();
            o[0] = 0u;
            o[1] = min(_spineWorld()->sequenceId, SPINE_ENTITIES);
            o[2] = SPINE_KEY_WORDS;
            o[3] = {{Ask}};
        }
        void _spineWorldListRow(uint id)
        {
            if (id >= min(_spineWorld()->sequenceId, SPINE_ENTITIES) || !_spineAlive(id)) return;
            uint* o = _spineOutbox_{{Rows}}();
            uint a = _spineNodes()[id].arch;
            if (a < {{MostArches}}u)
                for (uint w = 0u; w < min(SPINE_KEY_WORDS, {{MostKeyWords}}u); w++) o[{{Table}}u + a * {{MostKeyWords}}u + w] = _spineArch(a)[SPINE_A_KEY + w];
            uint at;
            InterlockedAdd(o[0], 1u, at);
            if (at >= {{MostRows}}u) return;
            SpineTreeRow tr = _spineTreeRows()[id];
            uint r = {{RowsAt}}u + at * {{RowWords}}u;
            o[r] = id + 1u;
            o[r + 1u] = tr.parent == SPINE_NONE ? 0u : tr.parent + 1u;
            o[r + 2u] = tr.parent == SPINE_NONE ? id : tr.index;
            o[r + 3u] = a;
        }

        """;

    /// <summary>
    /// The listing in <paramref name="words"/> when it answers ask <paramref name="ask"/>: each entity's id, tree parent and
    /// place, and its components' and tags' names; null when the words answer another ask.
    /// </summary>
    public static SpineListing? Read(SpinePlan plan, ReadOnlySpan<uint> words, uint ask)
    {
        if (words.Length < Words || words[3] != ask)
            return null;
        int keyWords = (int)Math.Min(words[2], MostKeyWords);
        uint[] table = words.Slice(Table, MostArches * MostKeyWords).ToArray();
        var names = new Dictionary<uint, (string[] Components, string[] Tags)>();
        (string[], string[]) Of(uint arch)
        {
            if (names.TryGetValue(arch, out var known))
                return known;
            if (arch >= MostArches)
                return names[arch] = ([], []);
            int at = (int)arch * MostKeyWords;
            bool Has(int kind) => kind >> 5 < keyWords && ((table[at + (kind >> 5)] >> (kind & 31)) & 1) != 0;
            return names[arch] = ([.. plan.Components.Where(c => Has(c.Kind) && !c.Name.StartsWith('_')).OrderBy(c => c.Kind).Select(c => c.Name)],
                [.. plan.Tags.Where(t => Has(t.Kind)).Select(t => t.Name)]);
        }
        int total = (int)Math.Min(words[0], int.MaxValue);
        var listed = new List<SpineListed>(Math.Min(total, MostRows));
        for (int i = 0; i < Math.Min(total, MostRows); i++)
        {
            int r = RowsAt + i * RowWords;
            if (words[r] == 0)
                continue;
            (string[] components, string[] tags) = Of(words[r + 3]);
            listed.Add(new SpineListed(words[r] - 1, words[r + 1] == 0 ? null : words[r + 1] - 1, words[r + 2], components, tags));
        }
        return new SpineListing(listed, total);
    }
}

/// <summary>An entity of a listing (<see cref="SpineWorldList.Read"/>): its id, its tree parent's, its place among its siblings (its id at the top), what it has.</summary>
public sealed record SpineListed(uint Id, uint? Parent, uint Place, IReadOnlyList<string> Components, IReadOnlyList<string> Tags);

/// <summary>A world's listing: the entities listed and how many are alive (more than listed past <see cref="SpineWorldList.MostRows"/>).</summary>
public sealed record SpineListing(IReadOnlyList<SpineListed> Entities, int Total);
