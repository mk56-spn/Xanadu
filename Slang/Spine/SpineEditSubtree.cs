using System.Linq;
using System.Text;
using XSlang.Frames;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The edit step's subtrees (<see cref="SpineEdits"/>): a delete or duplicate walks its entity's subtree in pre-order
/// into the step's order list (<c>marks[id]</c> its place + 1 while the row is in hand). A delete keeps, in the journal's
/// arena, a record of each entity (id, revision, tree parent and index, archetype key, every component's row and every
/// relation's rows) and every link component and link relation row aimed into the subtree from outside it (which the
/// despawn strips), sized by a parallel pass and written in place by each thread; its undo claims the same ids back
/// from the free stack at their revisions and records them again, tree, links and all, in one playback. A duplicate
/// keeps the ids it was given; its copies' <c>Entity</c> fields and link keys aimed inside the subtree aim at the
/// copies, and none has a scene's number (<see cref="SceneBlocks.NumberPrefix"/>) but in a copy made for the scene, whose
/// entities have numbers of their own and no names (<see cref="SpineEditScene"/>).
/// Every thread of the step's workgroup takes part; the walk and the free stack are thread 0's.
/// </summary>
internal static class SpineEditSubtree
{
    public static void Emit(StringBuilder sb, SpineEditCode code, SpineTables tables)
    {
        const string mark = "_spineIndexMarkKind(kind);";
        sb.AppendLine("""
            static const uint ED_SIZES = ED_MOST_ENTITIES, ED_SHARES = 2u * ED_MOST_ENTITIES, ED_SHARE_ITEMS = 2u * ED_MOST_ENTITIES + ED_THREADS;

            /// Lists `root`'s subtree in pre-order (marks[id] = its place + 1); refused when it is too big for one edit.
            void _spineEdWalkInto(uint* j, uint root)
            {
                uint* order = _spineEdOrder();
                uint* marks = _spineEdMarks();
                j[ED_H_CMDS] = 0u; j[ED_H_BYTES] = 0u; j[ED_H_ITEMS] = 0u;
                uint n = 0u, at = root;
                bool more = true;
                while (more)
                {
                    if (n + 1u >= ED_MOST_ENTITIES) { j[ED_H_N] = n; _spineEdRefuse(j, ED_S_TOOBIG); return; }
                    order[n] = at;
                    marks[at] = n + 1u;
                    n++;
                    SpineTreeRow tr = _spineTreeRows()[at];
                    if (tr.count > 0u) { at = _spineTreeBlock(tr.block)[0]; continue; }
                    more = false;
                    for (uint depth = 0u; at != root && depth <= SPINE_TREE_DEPTH; depth++)
                    {
                        SpineTreeRow cr = _spineTreeRows()[at];
                        SpineTreeRow pr = _spineTreeRows()[cr.parent];
                        if (cr.index + 1u < pr.count) { at = _spineTreeBlock(pr.block)[cr.index + 1u]; more = true; break; }
                        at = cr.parent;
                    }
                }
                j[ED_H_N] = n;
                j[ED_H_MODE] = ED_M_SUBTREE;
            }
            void _spineEdUnmark(uint t)
            {
                uint n = _spineEdJ()[ED_H_N];
                for (uint i = t; i < n; i += ED_THREADS) _spineEdMarks()[_spineEdOrder()[i]] = 0u;
            }

            /// Takes the ids marked ED_CLAIM out of the free stack, in its order, or past the sequence (up to `highest`, the
            /// ids skipped going free): a put back entity has its own id again.
            void _spineEdTakeClaimed(uint highest)
            {
                uint* marks = _spineEdMarks();
                uint* free = _spineFreeIds();
                uint top = _spineWorld()->freeTop;
                if (top > SPINE_ENTITIES) top = 0u;
                uint kept = 0u;
                for (uint i = 0u; i < top; i++)
                {
                    uint id = free[i];
                    if (id < SPINE_ENTITIES && (marks[id] & ED_CLAIM) != 0u) continue;
                    free[kept++] = id;
                }
                uint seq = _spineWorld()->sequenceId;
                if (highest >= seq && highest < SPINE_ENTITIES)
                {
                    for (uint id = seq; id < highest; id++)
                        if ((marks[id] & ED_CLAIM) == 0u) free[kept++] = id;
                    _spineWorld()->sequenceId = highest + 1u;
                }
                _spineWorld()->freeTop = kept;
            }
            /// A fresh duplicate's ids, as a spawn takes them (the free stack's top, then the sequence), with their revisions.
            void _spineEdTakeIds(uint n, uint pay)
            {
                uint top = _spineWorld()->freeTop;
                if (top > SPINE_ENTITIES) top = 0u;
                uint fromFree = min(top, n), seq = _spineWorld()->sequenceId;
                uint* free = _spineFreeIds();
                for (uint k = 0u; k < n; k++)
                {
                    uint id = k < fromFree ? free[top - 1u - k] : seq + (k - fromFree);
                    _spineEdPut(pay + 1u + 2u * k, id);
                    _spineEdPut(pay + 2u + 2u * k, _spineNodes()[id].rev);
                }
                _spineWorld()->freeTop = top - fromFree;
                _spineWorld()->sequenceId = seq + (n - fromFree);
            }
            /// The ids an undone delete or a redone duplicate puts back, claimed at their revisions; refused when one is alive.
            void _spineEdClaimSubtree(uint* j, bool undo)
            {
                uint op = j[ED_ROW_AT + ED_R_OP], pay = j[ED_H_PAY];
                if (undo == (op == ED_OP_DUPLICATE)) return;
                uint n = _spineEdGet(pay), highest = 0u;
                uint* marks = _spineEdMarks();
                for (uint i = 0u; i < n; i++)
                {
                    uint id = undo ? _spineEdGet(pay + _spineEdGet(pay + 3u + i)) : _spineEdGet(pay + 1u + 2u * i);
                    if (id >= SPINE_ENTITIES || _spineAlive(id)) { _spineEdRefuse(j, ED_S_CONFLICT); return; }
                }
                for (uint i = 0u; i < n; i++)
                {
                    uint id = undo ? _spineEdGet(pay + _spineEdGet(pay + 3u + i)) : _spineEdGet(pay + 1u + 2u * i);
                    marks[id] |= ED_CLAIM;
                    highest = max(highest, id);
                }
                _spineEdTakeClaimed(highest);
                for (uint i = 0u; i < n; i++)
                {
                    uint at = undo ? pay + _spineEdGet(pay + 3u + i) : pay + 1u + 2u * i;
                    uint id = _spineEdGet(at);
                    marks[id] &= ~ED_CLAIM;
                    _spineNodes()[id].rev = _spineEdGet(at + 1u);
                }
            }

            /// Words entity `id`'s record takes, and the commands and value bytes recording it again costs.
            uint _spineEdRecordWords(uint id, inout uint cmds, inout uint bytes)
            {
                uint a = _spineNodes()[id].arch;
                uint words = 4u + SPINE_KEY_WORDS;
                cmds += 2u;
                bytes += 16u;
                for (uint k = 0u; k < SPINE_KINDS; k++)
                {
                    if (!_spineArchHas(a, k)) continue;
                    cmds += 1u;
                    if (k < _spineComponentKinds) { words += _spineStrides()[k] / 4u; bytes += _spineStrides()[k]; }
                }
                if (_spineArch(a)[SPINE_A_KEY + SPINE_KEY_PREFAB] != 0u) cmds += 1u;
                return words + _spineEdRelationWords(id, cmds, bytes);
            }
            void _spineEdSize(uint t)
            {
                uint* j = _spineEdJ();
                uint* order = _spineEdOrder();
                uint n = j[ED_H_N];
                for (uint i = t; i < n; i += ED_THREADS)
                {
                    uint cmds = 0u, bytes = 0u, was;
                    order[ED_SIZES + i] = _spineEdRecordWords(order[i], cmds, bytes);
                    InterlockedAdd(j[ED_H_CMDS], cmds, was);
                    InterlockedAdd(j[ED_H_BYTES], bytes, was);
                }
                uint items = 0u, words = 0u;
                if (j[ED_ROW_AT + ED_R_OP] == ED_OP_DELETE) _spineEdOutside(t, false, 0u, items, words);
                order[ED_SHARES + t] = words;
                order[ED_SHARE_ITEMS + t] = items;
            }
            /// Thread 0: each record's and each thread's outside share's place in the payload, its words, and whether the
            /// world's caps take putting it back (a delete) or making it (a duplicate) in one playback.
            void _spineEdSized(uint* j)
            {
                uint* order = _spineEdOrder();
                uint n = j[ED_H_N];
                if (j[ED_ROW_AT + ED_R_OP] == ED_OP_DUPLICATE)
                {
                    j[ED_H_WORDS] = 1u + 2u * n;
                    uint top = min(_spineWorld()->freeTop, SPINE_ENTITIES), seq = _spineWorld()->sequenceId;
                    if (top + (seq < SPINE_ENTITIES ? SPINE_ENTITIES - seq : 0u) < n) { _spineEdRefuse(j, ED_S_IDSFULL); return; }
                }
                else
                {
                    uint at = 3u + n;
                    for (uint i = 0u; i < n; i++) { uint w = order[ED_SIZES + i]; order[ED_SIZES + i] = at; at += w; }
                    order[ED_SIZES + n] = at;
                    uint outside = at, items = 0u;
                    for (uint s = 0u; s < ED_THREADS; s++)
                    {
                        uint w = order[ED_SHARES + s];
                        order[ED_SHARES + s] = at;
                        at += w;
                        items += order[ED_SHARE_ITEMS + s];
                    }
                    j[ED_H_ITEMS] = items;
                    j[ED_H_CMDS] += items;
                    j[ED_H_BYTES] += (at - outside) * 4u + 16u * items;
                    j[ED_H_WORDS] = at;
                }
                if (j[ED_H_CMDS] + n > SPINE_CMDS || j[ED_H_BYTES] > SPINE_VALUE_BYTES) _spineEdRefuse(j, ED_S_TOOBIG);
            }

            void _spineEdKeepRecord(uint id, uint pos)
            {
                SpineNode node = _spineNodes()[id];
                SpineTreeRow tr = _spineTreeRows()[id];
                _spineEdPut(pos, id);
                _spineEdPut(pos + 1u, node.rev);
                _spineEdPut(pos + 2u, tr.parent);
                _spineEdPut(pos + 3u, tr.parent == SPINE_NONE ? 0u : tr.index);
                pos += 4u;
                for (uint w = 0u; w < SPINE_KEY_WORDS; w++) _spineEdPut(pos + w, _spineArch(node.arch)[SPINE_A_KEY + w]);
                pos += SPINE_KEY_WORDS;
                for (uint k = 0u; k < _spineComponentKinds; k++)
                {
                    if (!_spineArchHas(node.arch, k)) continue;
                    uint stride = _spineStrides()[k];
                    uint* row = (uint*)_spineRowAt(id, k, stride);
                    for (uint w = 0u; w < stride / 4u; w++) _spineEdPut(pos + w, row[w]);
                    pos += stride / 4u;
                }
                _spineEdKeepRelations(id, pos);
            }
            void _spineEdPutRecord(uint pos)
            {
                uint id = _spineEdGet(pos), parent = _spineEdGet(pos + 2u), index = _spineEdGet(pos + 3u);
                uint key = pos + 4u;
                pos = key + SPINE_KEY_WORDS;
                _spineRecord(id, SPINE_OP_CREATE, 0u, SPINE_NONE);
                for (uint k = 0u; k < SPINE_KINDS; k++)
                {
                    if (((_spineEdGet(key + (k >> 5u)) >> (k & 31u)) & 1u) == 0u) continue;
                    if (k < _spineComponentKinds) { _spineEdAddFrom(id, k, pos); pos += _spineStrides()[k] / 4u; }
                    else _spineRecord(id, SPINE_OP_ADD, k, SPINE_NONE);
                }
                uint prefab = _spineEdGet(key + SPINE_KEY_PREFAB);
                if (prefab != 0u) _spineSetPrefab(id, prefab);
                _spineEdPutRelations(id, pos);
                if (parent != SPINE_NONE) _spineTreeInsert(id, parent, index);
            }
            /// An `Entity` aimed inside the subtree in hand (alive, its revision current) aims at its copy instead.
            Entity _spineEdRemap(Entity e, uint pay)
            {
                if (e.id >= SPINE_ENTITIES) return e;
                uint m = _spineEdMarks()[e.id];
                if (m == 0u || (m & ED_CLAIM) != 0u || _spineNodes()[e.id].rev != e.gen) return e;
                Entity r = { _spineEdGet(pay + 1u + 2u * (m - 1u)), _spineEdGet(pay + 2u + 2u * (m - 1u)) };
                return r;
            }

            /// A delete keeps its records and what aims at the subtree from outside; a duplicate takes its ids.
            void _spineEdKeepSubtree(uint t, uint pay)
            {
                uint* j = _spineEdJ();
                uint* order = _spineEdOrder();
                uint n = j[ED_H_N];
                if (j[ED_ROW_AT + ED_R_OP] == ED_OP_DUPLICATE)
                {
                    if (t == 0u && pay != SPINE_NONE) { _spineEdPut(pay, n); _spineEdTakeIds(n, pay); }
                    return;
                }
                if (pay == SPINE_NONE) return;
                if (t == 0u) { _spineEdPut(pay, n); _spineEdPut(pay + 1u, j[ED_H_ITEMS]); _spineEdPut(pay + 2u, order[ED_SIZES + n]); }
                for (uint i = t; i < n; i += ED_THREADS)
                {
                    _spineEdPut(pay + 3u + i, order[ED_SIZES + i]);
                    _spineEdKeepRecord(order[i], pay + order[ED_SIZES + i]);
                }
                uint items = 0u, words = 0u;
                _spineEdOutside(t, true, pay + order[ED_SHARES + t], items, words);
            }
            void _spineEdDoSubtree(uint t, uint pay)
            {
                uint* j = _spineEdJ();
                uint* order = _spineEdOrder();
                uint n = j[ED_H_N];
                if (j[ED_ROW_AT + ED_R_OP] == ED_OP_DELETE)
                {
                    for (uint i = t; i < n; i += ED_THREADS) _spineRecord(order[i], SPINE_OP_DELETE, 0u, SPINE_NONE);
                    return;
                }
                if (pay == SPINE_NONE) return;
                for (uint i = t; i < n; i += ED_THREADS) _spineEdCopy(i, pay);
                if (t == 0u) j[ED_H_LAST] = _spineEdGet(pay + 1u);
            }
            void _spineEdUndoSubtree(uint t, uint pay)
            {
                uint* j = _spineEdJ();
                uint n = _spineEdGet(pay);
                if (j[ED_ROW_AT + ED_R_OP] == ED_OP_DUPLICATE)
                {
                    for (uint i = t; i < n; i += ED_THREADS)
                    {
                        uint id = _spineEdGet(pay + 1u + 2u * i);
                        if (_spineAlive(id) && _spineNodes()[id].rev == _spineEdGet(pay + 2u + 2u * i)) _spineRecord(id, SPINE_OP_DELETE, 0u, SPINE_NONE);
                    }
                    return;
                }
                for (uint i = t; i < n; i += ED_THREADS) _spineEdPutRecord(pay + _spineEdGet(pay + 3u + i));
                if (t == 0u) _spineEdPutOutside(pay + _spineEdGet(pay + 2u), _spineEdGet(pay + 1u));
            }
            """);
        sb.AppendLine($$"""
            void _spineEdCopy(uint i, uint pay)
            {
                uint* marks = _spineEdMarks();
                uint old = _spineEdOrder()[i], made = _spineEdGet(pay + 1u + 2u * i);
                _spineRecord(made, SPINE_OP_CREATE, 0u, SPINE_NONE);
                uint a = _spineNodes()[old].arch, page = _spineEdRow()[ED_R_NUMBER];
                for (uint kind = 0u; kind < SPINE_KINDS; kind++)
                {
                    if (!_spineArchHas(a, kind) || (page == 0u ? _spineEdNumbers(kind) : _spineEdNames(kind))) continue;
                    if (kind >= _spineComponentKinds) { _spineRecord(made, SPINE_OP_ADD, kind, SPINE_NONE); continue; }
                    uint stride = _spineStrides()[kind];
                    uint o = _spineValueAlloc(stride);
                    if (o == SPINE_NONE) return;
                    uint* dst = (uint*)(_spineValuesAt() + uint64_t(o));
                    uint* src = (uint*)_spineRowAt(old, kind, stride);
                    for (uint w = 0u; w < stride / 4u; w++) dst[w] = src[w];
                    _spineEdRemapRow(kind, uint64_t(dst), pay);
                    if (_spineEdNumbers(kind)) dst[0] ^= page;
                    {{mark}}
                    _spineRecord(made, SPINE_OP_ADD, kind, o);
                }
                uint prefab = _spineArch(a)[SPINE_A_KEY + SPINE_KEY_PREFAB];
                if (prefab != 0u) _spineSetPrefab(made, prefab);
                _spineEdCopyRelations(old, made, pay);
                SpineTreeRow tr = _spineTreeRows()[old];
                if (i == 0u) { if (tr.parent != SPINE_NONE) _spineTreeInsert(made, tr.parent, tr.index + 1u); }
                else if (tr.parent < SPINE_ENTITIES && marks[tr.parent] != 0u)
                    _spineTreeInsert(made, _spineEdGet(pay + 1u + 2u * (marks[tr.parent] - 1u)), tr.index);
            }
            """);
        SpineEditKinds.Emit(sb, code, tables);
    }
}
