using System.Collections.Generic;
using XSlang;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The entity tree on the Spine (Docs/xslang/spine.md §9.4e), mirroring Friflo's <c>TreeNode</c> and
/// <c>EntityStore.AddChild</c> / <c>InsertChild</c> / <c>RemoveChild</c>: each entity has at most one parent and an
/// ordered run of children. An id's row in the world (<see cref="SpineWorldLayout.TreeRows"/>) holds its parent, its
/// index among its siblings, its child count and the heap-pool block its children's ids sit in, in order (a power of
/// two of them, at least <see cref="MinChildren"/>). Reading is direct; a change of shape is a command, recorded like
/// <c>add</c> and played back after the step (<see cref="SpineTreePlayback"/>).
/// </summary>
internal static class SpineTree
{
    // Command ops past the world's four and the relations' two: the child is the command's entity, the parent its value (an insert's value
    // is a values-arena offset holding the parent and the index).
    public const int OpAdopt = SpineWorldAbi.OpRelRemove + 1, OpInsert = OpAdopt + 1, OpOrphan = OpAdopt + 2;

    /// <summary>A parent's children block holds at least this many ids; it doubles past them.</summary>
    public const int MinChildren = 4;

    // The tree's counters (SpineWorldLayout.TreeMetaWords).
    public const int MetaCommands = 0, MetaEntries = 1, MetaDeletes = 2, MetaRewrites = 3, MetaChanges = 4, MetaSort = 5;

    public static string Header() => $$"""
        static const uint SPINE_OP_ADOPT = {{OpAdopt}}u, SPINE_OP_INSERT = {{OpInsert}}u, SPINE_OP_ORPHAN = {{OpOrphan}}u;
        static const uint SPINE_TM_COMMANDS = {{MetaCommands}}u, SPINE_TM_ENTRIES = {{MetaEntries}}u, SPINE_TM_DELETES = {{MetaDeletes}}u;
        static const uint SPINE_TM_REWRITES = {{MetaRewrites}}u, SPINE_TM_CHANGES = {{MetaChanges}}u, SPINE_TM_SORT = {{MetaSort}}u;

        /// An id's place in the entity tree: its parent (SPINE_NONE: none), its index among its siblings, how many
        /// children it has and the pool block holding their ids in order (SPINE_NONE: none).
        struct SpineTreeRow { uint parent; uint index; uint count; uint block; };
        SpineTreeRow* _spineTreeRows() { return (SpineTreeRow*)(_spineWorldBase() + SPINE_AT_TREE_ROWS); }
        /// A playback's tree entries: (parent, group << 24 | key, command, scratch); see SpineTreePlayback.
        uint4* _spineTreeEntries() { return (uint4*)(_spineWorldBase() + SPINE_AT_TREE_ENTRIES); }
        uint4* _spineTreeRewrites() { return (uint4*)(_spineWorldBase() + SPINE_AT_TREE_REWRITES); }
        uint* _spineTreeDeletes() { return (uint*)(_spineWorldBase() + SPINE_AT_TREE_DELETES); }
        uint* _spineTreeMeta() { return (uint*)(_spineWorldBase() + SPINE_AT_TREE_META); }
        uint* _spineTreeBlock(uint block) { return (uint*)(_spinePoolAt() + uint64_t(block)); }
        /// The children a block holds room for, for `count` of them: a power of two, at least {{MinChildren}}.
        uint _spineTreeRoom(uint count) { return count <= {{MinChildren}}u ? {{MinChildren}}u : 1u << (firstbithigh(count - 1u) + 1u); }

        uint _spineIdOf(Entity e) { return _spineSame(e) ? e.id : SPINE_NONE; }
        uint _spineIdOf(uint id) { return id; }
        Entity _spineEntityOf(uint id)
        {
            if (id >= SPINE_ENTITIES) return ENTITY_NONE;
            Entity e = { id, _spineNodes()[id].rev };
            return e;
        }

        // ── Reading the tree (Friflo's Entity.Parent, ChildCount, ChildEntities[i], GetChildIndex) ──
        /// Its parent, or none.
        Entity parentOf(uint id) { return id < SPINE_ENTITIES ? _spineEntityOf(_spineTreeRows()[id].parent) : ENTITY_NONE; }
        Entity parentOf(Entity e) { return _spineLive(e) ? parentOf(e.id) : ENTITY_NONE; }
        /// How many children it has.
        uint childCount(uint id) { return id < SPINE_ENTITIES ? _spineTreeRows()[id].count : 0u; }
        uint childCount(Entity e) { return _spineLive(e) ? childCount(e.id) : 0u; }
        /// Its child at index `i`, in order; none past its last.
        Entity childAt(uint id, uint i)
        {
            if (id >= SPINE_ENTITIES) return ENTITY_NONE;
            SpineTreeRow r = _spineTreeRows()[id];
            return i < r.count ? _spineEntityOf(_spineTreeBlock(r.block)[i]) : ENTITY_NONE;
        }
        Entity childAt(Entity e, uint i) { return _spineLive(e) ? childAt(e.id, i) : ENTITY_NONE; }
        /// Its index among its parent's children; 0 when it has no parent.
        uint childIndex(uint id)
        {
            if (id >= SPINE_ENTITIES) return 0u;
            SpineTreeRow r = _spineTreeRows()[id];
            return r.parent != SPINE_NONE ? r.index : 0u;
        }
        uint childIndex(Entity e) { return _spineLive(e) ? childIndex(e.id) : 0u; }
        /// Playbacks so far that changed the tree: a cache of anything worked out from the tree holds while it stands.
        property uint treeChanges { get { return _spineTreeMeta()[SPINE_TM_CHANGES]; } }

        // ── Recording: `add child c to p [at i];`, `remove child c from p;` ──
        // What is already so is not recorded (as _spineAddTag): a child already under `p`, already at `i`, or not under `p`.
        void _spineTreeAdopt(uint c, uint p)
        {
            if (c < SPINE_ENTITIES && _spineTreeRows()[c].parent == p) return;
            _spineRecord(c, SPINE_OP_ADOPT, 0u, p);
        }
        void _spineTreeInsert(uint c, uint p, uint i)
        {
            if (c < SPINE_ENTITIES && _spineTreeRows()[c].parent == p && _spineTreeRows()[c].index == i) return;
            uint o = _spineValueAlloc(8u);
            if (o == SPINE_NONE) return;
            uint* v = (uint*)(_spineValuesAt() + uint64_t(o));
            v[0] = p; v[1] = i;
            _spineRecord(c, SPINE_OP_INSERT, 0u, o);
        }
        void _spineTreeOrphan(uint c, uint p)
        {
            if (c >= SPINE_ENTITIES || _spineTreeRows()[c].parent != p) return;
            _spineRecord(c, SPINE_OP_ORPHAN, 0u, p);
        }
        """;

    /// <summary>
    /// <c>add child c to p;</c> (Friflo's <c>AddChild</c>: after its last child), <c>add child c to p at i;</c>
    /// (<c>InsertChild</c>) and <c>remove child c from p;</c> (<c>RemoveChild</c>) at <paramref name="k"/>, lowered to
    /// their recording calls; <c>c</c> and <c>p</c> are entities or ids.
    /// </summary>
    public static bool TryLower(List<XsToken> tokens, int k, string body, out string lowered, out int end)
    {
        lowered = "";
        end = k;
        bool add = tokens[k].Text == "add";
        if (!(add || tokens[k].Text == "remove") || k + 2 >= tokens.Count || !tokens[k + 1].Is("child") || !tokens[k + 2].IsWord)
            return false;
        string statement = add ? "add child c to p [at i];" : "remove child c from p;";
        int semi = Stop(tokens, k + 2, ";", null);
        int link = Stop(tokens, k + 2, add ? "to" : "from", null);
        if (semi >= tokens.Count || link >= semi || link == k + 2)
            throw new XsError("<spine>", tokens[k].Line, $"{tokens[k].Text} child: write {statement}");
        int at = add ? Stop(tokens, link + 1, "at", "<") : semi;
        at = at < semi ? at : semi;
        string Between(int from, int to) => body[tokens[from].Start..tokens[to].Start].Trim();
        string child = $"_spineIdOf({Between(k + 2, link)})", parent = $"_spineIdOf({Between(link + 1, at)})";
        if (link + 1 >= at || (at < semi && at + 1 >= semi))
            throw new XsError("<spine>", tokens[k].Line, $"{tokens[k].Text} child: write {statement}");
        lowered = !add ? $"_spineTreeOrphan({child}, {parent});"
            : at < semi ? $"_spineTreeInsert({child}, {parent}, uint({Between(at + 1, semi)}));"
            : $"_spineTreeAdopt({child}, {parent});";
        end = semi;
        return true;
    }

    /// <summary>The first <paramref name="word"/> at the top level from <paramref name="from"/> (not followed by <paramref name="unless"/>); the count when none.</summary>
    private static int Stop(List<XsToken> tokens, int from, string word, string? unless)
    {
        int depth = 0;
        for (int i = from; i < tokens.Count; i++)
        {
            XsToken t = tokens[i];
            if (depth == 0 && t.Is(word) && !(unless is not null && i + 1 < tokens.Count && tokens[i + 1].Is(unless)))
                return i;
            if (depth == 0 && t.Is(";"))
                return word == ";" ? i : tokens.Count;
            depth += t.Is("(") || t.Is("[") || t.Is("{") ? 1 : t.Is(")") || t.Is("]") || t.Is("}") ? -1 : 0;
        }
        return tokens.Count;
    }

    /// <summary>The init pass's lines for id <c>i</c>: no parent, no children; and the counters, zeroed.</summary>
    public const string Init = """
            if (i < SPINE_ENTITIES) { SpineTreeRow tr = { SPINE_NONE, 0u, 0u, SPINE_NONE }; _spineTreeRows()[i] = tr; }
            if (i < 8u) _spineTreeMeta()[i] = 0u;
        """;
}
