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
        SpineTreeRow* _spineTreeRows() { return (SpineTreeRow*)(_spineEntityTables() + uint64_t({{SpineWorldLayout.NodeBytes}}u * _spineFrame.ids)); }
        /// A playback's tree entries: (parent, group << 24 | key, command, scratch); see SpineTreePlayback.
        uint4* _spineTreeEntries() { return (uint4*)(_spineFoldBase() + uint64_t(32u * _spineFrame.fold)); }
        uint4* _spineTreeRewrites() { return (uint4*)(_spineFoldBase() + uint64_t(64u * _spineFrame.fold)); }
        uint* _spineTreeMeta() { return (uint*)(_spineWorldBase() + SPINE_AT_TREE_META); }
        uint* _spineTreeBlock(uint block) { return (uint*)(_spinePoolAt() + uint64_t(block)); }
        /// The children a block holds room for, for `count` of them: a power of two, at least {{MinChildren}}.
        uint _spineTreeRoom(uint count) { return count <= {{MinChildren}}u ? {{MinChildren}}u : 1u << (firstbithigh(count - 1u) + 1u); }

        uint _spineIdOf(Entity e) { return select(_spineSame(e), e.id, SPINE_NONE); }
        uint _spineIdOf(uint id) { return id; }
        /// A live entity's id; SPINE_NONE for any other handle.
        uint _spineLiveId(Entity e) { return select(_spineLive(e), e.id, SPINE_NONE); }
        Entity _spineEntityOf(uint id)
        {
            Entity e = { select(id < SPINE_ENTITIES, id, SPINE_NONE), select(id < SPINE_ENTITIES, _spineNodeOf(id)->rev, 0u) };
            return e;
        }
        SpineTreeRow* _spineTreeRowOf(uint id) { return _spineTreeRows() + min(id, SPINE_ENTITIES - 1u); }
        uint _spineParentOf(uint id) { return select(id < SPINE_ENTITIES, _spineTreeRowOf(id)->parent, SPINE_NONE); }

        // ── Reading the tree (Friflo's Entity.Parent, ChildCount, ChildEntities[i], GetChildIndex) ──
        /// Its parent, or none.
        Entity parentOf(uint id) { return _spineEntityOf(_spineParentOf(id)); }
        Entity parentOf(Entity e) { return parentOf(_spineLiveId(e)); }
        /// How many children it has.
        uint childCount(uint id) { return select(id < SPINE_ENTITIES, _spineTreeRowOf(id)->count, 0u); }
        uint childCount(Entity e) { return childCount(_spineLiveId(e)); }
        /// Its child at index `i`, in order; none past its last.
        Entity childAt(uint id, uint i)
        {
            uint child = SPINE_NONE;
            if (i < childCount(id)) child = _spineTreeBlock(_spineTreeRows()[id].block)[i];
            return _spineEntityOf(child);
        }
        Entity childAt(Entity e, uint i) { return childAt(_spineLiveId(e), i); }
        /// Its index among its parent's children; 0 when it has no parent.
        uint childIndex(uint id)
        {
            return select(_spineParentOf(id) != SPINE_NONE, _spineTreeRowOf(id)->index, 0u);
        }
        uint childIndex(Entity e) { return childIndex(_spineLiveId(e)); }
        /// Playbacks so far that changed the tree: a cache of anything worked out from the tree holds while it stands.
        property uint treeChanges { get { return _spineTreeMeta()[SPINE_TM_CHANGES]; } }

        // ── Recording: `add child c to p [at i];`, `remove child c from p;` ──
        // What is already so is not recorded (as _spineAddTag): a child already under `p`, already at `i`, or not under `p`.
        void _spineTreeAdopt(uint c, uint p)
        {
            if (or(c >= SPINE_ENTITIES, _spineTreeRowOf(c)->parent != p)) _spineRecord(c, SPINE_OP_ADOPT, 0u, p);
        }
        /// A child or parent as written, an entity or an id, kept to be looked at in a loop (SpineTree.TryLowerRun).
        uint3 _spineKin(Entity e) { return uint3(e.id, e.gen, 1u); }
        uint3 _spineKin(uint id) { return uint3(id, 0u, 0u); }
        uint _spineIdOf(uint3 kin) { Entity e = { kin.x, kin.y }; return kin.z == 0u ? kin.x : _spineIdOf(e); }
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
            if (and(c < SPINE_ENTITIES, _spineTreeRowOf(c)->parent == p)) _spineRecord(c, SPINE_OP_ORPHAN, 0u, p);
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

    /// <summary>
    /// A run of <c>add child c to p;</c> statements at <paramref name="k"/> as one loop over what they name: a panel puts
    /// its parts together with dozens, and each recorded by code of its own costs the driver some 15 ms.
    /// </summary>
    public static bool TryLowerRun(List<XsToken> tokens, int k, string body, out string lowered, out int end)
    {
        const int least = 3;
        (lowered, end) = ("", k);
        // The first of a run under an unbraced if stands apart from the rest.
        if (k > 0 && tokens[k - 1].Text is not (";" or "{" or "}"))
            return false;
        List<string> children = [], parents = [];
        int at = k;
        while (at + 2 < tokens.Count && tokens[at].Is("add") && tokens[at + 1].Is("child"))
        {
            int semi = Stop(tokens, at + 2, ";", null), link = Stop(tokens, at + 2, "to", null);
            if (semi >= tokens.Count || link >= semi || link == at + 2 || link + 1 == semi || Stop(tokens, link + 1, "at", "<") < semi)
                break;
            // As many lines as it was written on, so an error in what follows is still told where it stands.
            string lines = new('\n', children.Count == 0 ? 0 : tokens[at].Line - tokens[end].Line);
            children.Add($"{lines}_spineKin({body[tokens[at + 2].Start..tokens[link].Start].Trim()})");
            parents.Add($"_spineKin({body[tokens[link + 1].Start..tokens[semi].Start].Trim()})");
            end = semi;
            at = semi + 1;
        }

        if (children.Count < least)
            return false;
        lowered = $"{{ uint3 _kids[{children.Count}] = {{ {string.Join(", ", children)} }}, _over[{children.Count}] = {{ {string.Join(", ", parents)} }}; "
            + $"for (uint _k = 0u; _k < {children.Count}u; _k++) _spineTreeAdopt(_spineIdOf(_kids[_k]), _spineIdOf(_over[_k])); }}";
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
}
