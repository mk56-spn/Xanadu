module learn.tree;
use engine.item;
import xanadu.art;

// The entity tree (Docs/xslang/spine.md §9.4e): one thread builds a small tree and changes it a step a frame (append,
// insert, move, remove, grow past a block, thin out, despawn a parent, reparent), checking each step's result the
// frame after its playback. A cell a step: grey waits, green held, red did not.

public tag TreeStrip;

const uint TreeSteps = 10u;
const uint TreeBrood = 40u; // children given to one parent in one frame: past its first block of 4, 8, 16 and 32
const uint TreeHalf = 20u;

/// The names of the tree's entities, as slots in tree_run.ids.
const uint TR = 0u, TA = 1u, TB = 2u, TC = 3u, TD = 4u, TE = 5u, TBrood = 6u;

/// Its children are these ids, in order (none past `n`).
bool treeHolds(uint p, uint n, uint4 want)
{
    if (childCount(p) != n) return false;
    for (uint i = 0u; i < n; i++) {
        uint c = childAt(p, i).id;
        if (c != want[i] || parentOf(c).id != p || childIndex(c) != i) return false;
    }
    return true;
}

/// One thread: checks the last step, records the next.
system tree_run once
{
    list uint ids[64];
    list uint step[1];
    list uint result[16]; // per step: 0 waiting, 1 held, 2 did not

    uint k = step[0];
    if (k > TreeSteps) return;
    bool held = true;
    uint r = ids[TR], a = ids[TA], b = ids[TB], c = ids[TC], d = ids[TD], e = ids[TE];

    // ── What the last step should have left ──
    if (k == 1u) held = treeHolds(r, 3u, uint4(a, b, c, 0u)) && parentOf(r) is none;
    if (k == 2u) held = treeHolds(r, 4u, uint4(a, d, b, c));
    if (k == 3u) held = treeHolds(r, 4u, uint4(d, b, c, a));
    if (k == 4u) held = treeHolds(r, 3u, uint4(d, c, a, 0u)) && parentOf(b) is none && treeHolds(a, 1u, uint4(e, 0u, 0u, 0u));
    if (k == 5u) {
        held = childCount(d) == TreeBrood;
        for (uint i = 0u; i < TreeBrood; i++)
            held = held && childAt(d, i).id == ids[TBrood + i] && childIndex(ids[TBrood + i]) == i;
    }
    if (k == 6u) {
        held = childCount(d) == TreeHalf;
        for (uint i = 0u; i < TreeHalf; i++)
            held = held && childAt(d, i).id == ids[TBrood + 2u * i + 1u] && childIndex(ids[TBrood + 2u * i + 1u]) == i;
        for (uint i = 0u; i < TreeHalf; i++) held = held && parentOf(ids[TBrood + 2u * i]) is none;
    }
    if (k == 7u) held = treeHolds(r, 2u, uint4(d, c, 0u, 0u)) && parentOf(e) is none && childCount(e) == 0u;
    if (k == 8u) held = treeHolds(r, 1u, uint4(d, 0u, 0u, 0u)) && childAt(d, TreeHalf).id == c && parentOf(c).id == d;
    if (k == 9u) held = treeHolds(r, 1u, uint4(d, 0u, 0u, 0u)) && childCount(d) == TreeHalf + 1u;
    if (k == TreeSteps) {
        held = childCount(d) == TreeHalf + 2u;
        held = held && childAt(d, 0u).id == c && childAt(d, 1u).id == b && childAt(d, TreeHalf + 1u).id == e;
        for (uint i = 1u; i < TreeHalf; i++)
            held = held && childAt(d, i + 1u).id == ids[TBrood + 2u * i + 1u] && childIndex(ids[TBrood + 2u * i + 1u]) == i + 1u;
        held = held && parentOf(ids[TBrood + 1u]) is none && childIndex(e) == TreeHalf + 1u;
    }
    if (k > 0u) result[k - 1u] = held ? 1u : 2u;

    // ── The next step ──
    if (k == 0u) {
        let strip = spawn;
        add TreeStrip to strip;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to strip;
        add Target(FinalFrame) to strip;
        add DrawOrder(0u) to strip;
        ids[63] = strip.id;
        for (uint i = 0u; i < TBrood + TreeBrood; i++) { let n = spawn; ids[i] = n.id; }
        ids[TR] = strip.id; // the strip itself is the root, so INSPECT shows the tree
        r = ids[TR]; a = ids[TA]; b = ids[TB]; c = ids[TC];
        add child a to r;                       // appended, in the order recorded
        add child b to r;
        add child c to r;
    }
    if (k == 1u) add child d to r at 1u;          // [a d b c]
    if (k == 2u) add child a to r at 3u;          // a move: the index counts the others, so [d b c a]
    if (k == 3u) {
        remove child b from r;                   // [d c a]
        add child e to a;                        // a grandchild
    }
    if (k == 4u)
        for (uint i = 0u; i < TreeBrood; i++) add child ids[TBrood + i] to d;
    if (k == 5u)
        for (uint i = 0u; i < TreeBrood; i += 2u) remove child ids[TBrood + i] from d;
    if (k == 6u) despawn parentOf(e);             // a: it leaves r, and e floats free, as in Friflo
    if (k == 7u) add child c to d;                // reparented: out of r, last under d
    if (k == 8u) add child c to d;                // already so: nothing recorded, nothing changes
    if (k == 9u) {                                // four changes to one parent in one playback:
        add child c to d at 0u;                  // each insert ends at the index it asked for,
        add child b to d at 0u;                  // two asking one index go in the order recorded: [c b …]
        add child e to d;                        // appends go last,
        remove child ids[TBrood + 1u] from d;    // and the rest keep their order
    }

    at<DrawRect>(ids[63])->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
    step[0] = k + 1u;
}

system tree_strip_look
    each fragment px of entity e with TreeStrip
{
    ItemInput i = itemInput(px);
    uint cell = min(uint(i.uv.x * float(TreeSteps)), TreeSteps - 1u);
    uint r = tree_run.result[cell];
    float3 rgb = r == 1u ? float3(0.2, 0.8, 0.3) : r == 2u ? float3(0.9, 0.2, 0.2) : float3(0.3, 0.3, 0.32);
    float2 f = frac(i.uv * float2(float(TreeSteps), 1.0));
    bool inside = f.x > 0.08 && f.x < 0.92 && i.uv.y > 0.35 && i.uv.y < 0.65;
    merge float4(inside ? rgb : float3(0.05, 0.05, 0.06), 1.0) into e.target with blend mix;
}
