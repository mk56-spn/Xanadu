using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Pick and inspect for the IDE's builds (Docs/xslang/spine.md §12.4). Every look's fragment on the final frame at the
/// picked pixel (<see cref="Pixel"/>, x + 1 and y + 1 packed in 16 bits each; 0 none) records its entity into the
/// <see cref="Picked"/> outbox: up to <see cref="Slots"/> entities, each once with its nearest depth, its paint order
/// (draw prep's: its <c>DrawOrder</c>, else its id) and whether its look is opaque, so the one on top comes first
/// (<see cref="Under"/>). Each frame a
/// one-thread system clears that and copies the inspected entity (<see cref="Inspected"/>, its id + 1; 0 none) into the
/// <see cref="Rows"/> outbox: alive, its revision, its archetype's key, then every component's row it has, a column's
/// 16-aligned row a component in kind order (<see cref="Read"/>), as far as <see cref="RowWords"/> reaches.
/// </summary>
public static class SpinePick
{
    public const string Pixel = "spinePickPixel";
    public const string Inspected = "spineInspected";
    public const string Picked = "spinePicked";
    public const string Rows = "spineInspectRows";
    public const int Slots = 8;
    public const int RowWords = 2048;
    internal const string Frame = "spine_pick_frame";
    private const int SlotWords = 4;

    /// <summary>Whether <paramref name="name"/> is a scalar or an outbox of the pick's, not the author's to tune.</summary>
    public static bool Owns(string name) => name is Pixel or Inspected or Picked or Rows;

    /// <summary><paramref name="ir"/> with the pick's scalars, outboxes and its frame system.</summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        if (ir.Outboxes.Any(o => o.Name == Picked))
            return ir;
        return ir with
        {
            Uniforms = [.. ir.Uniforms, new SpineUniform(Pixel, "uint", ""), new SpineUniform(Inspected, "uint", "")],
            Outboxes = [.. ir.Outboxes, new SpineOutbox(Picked, "uint", (SlotWords * Slots).ToString(), false), new SpineOutbox(Rows, "uint", RowWords.ToString(), false)],
            Doll1Systems = [.. ir.Doll1Systems, new SpineDoll1System(Frame, IsPublic: false, new OnceDomain(), [], [], [], null, null, null,
                "_spinePickFrame();", [], [], 0, "spine-pick")],
        };
    }

    /// <summary>The helpers, in the shared header; empty in a plan without the pick.</summary>
    internal static string Header(SpineSlots slots) => !slots.Outboxes.Any(o => o.Name == Picked) ? "" : $$"""
        void _spinePickHere(float4 at, uint id, uint opaque)
        {
            uint p = _spineScalars()->{{Pixel}};
            if (p == 0u || _spineFrame.target != 0u || uint(at.x) + 1u != (p & 0xFFFFu) || uint(at.y) + 1u != (p >> 16u)) return;
            uint* r = _spineOutbox_{{Picked}}();
            for (uint k = 0u; k < {{Slots}}u; k++)
            {
                uint was, at3 = {{SlotWords}}u * k;
                InterlockedCompareExchange(r[at3], 0u, id + 1u, was);
                if (was != 0u && was != id + 1u) continue;
                InterlockedMin(r[at3 + 1u], asuint(saturate(at.z)), was);
                Entity e = { id, _spineNodes()[id].rev };
                r[at3 + 2u] = _spineHas_{{SpineLinks.Order}}(e) ? _spineAt_{{SpineLinks.Order}}(e)->order : id;
                r[at3 + 3u] = opaque;
                return;
            }
        }
        void _spinePickFrame()
        {
            uint* r = _spineOutbox_{{Picked}}();
            for (uint k = 0u; k < {{Slots}}u; k++) { r[{{SlotWords}}u * k] = 0u; r[{{SlotWords}}u * k + 1u] = 0xFFFFFFFFu; }
            uint* o = _spineOutbox_{{Rows}}();
            uint id = _spineScalars()->{{Inspected}};
            o[0] = 0u;
            if (id == 0u || !_spineAlive(id - 1u)) return;
            id -= 1u;
            uint a = _spineNodes()[id].arch;
            o[0] = 1u; o[1] = _spineNodes()[id].rev;
            for (uint w = 0u; w < SPINE_KEY_WORDS; w++) o[2u + w] = _spineArch(a)[SPINE_A_KEY + w];
            uint at = 2u + SPINE_KEY_WORDS;
            for (uint kind = 0u; kind < _spineComponentKinds; kind++)
            {
                uint words = _spineStrides[kind] / 4u;
                if (_spineArchHas(a, kind))
                {
                    uint* row = (uint*)_spineRowAt(id, kind, _spineStrides[kind]);
                    for (uint w = 0u; w < words && at + w < {{RowWords}}u; w++) o[at + w] = row[w];
                }
                at += words;
            }
        }

        """;

    /// <summary>
    /// A fragment entry's last line, recording its entity at the picked pixel when it paints something there (a fragment
    /// discarded or all but clear is not what the author sees); empty in a plan without the pick.
    /// </summary>
    internal static string Fragment(SpineSlots slots, bool opaque) =>
        slots.Outboxes.Any(o => o.Name == Picked) ? $"    if (_out.target0.a > 0.05) _spinePickHere(_in.svPos, _in.entityId, {(opaque ? 1 : 0)}u);" : "";

    /// <summary>
    /// The entities under the picked pixel, the one on top first, from the <see cref="Picked"/> outbox's words: ordered
    /// looks no opaque one hides, painted last first (draw prep's order, then id); then opaque ones, nearest first; then
    /// ordered ones an opaque look hides.
    /// </summary>
    public static List<uint> Under(ReadOnlySpan<uint> words)
    {
        var under = new List<(uint Id, uint Depth, uint Order, bool Opaque)>();
        for (int k = 0; SlotWords * k + 3 < words.Length && k < Slots; k++)
            if (words[SlotWords * k] != 0)
                under.Add((words[SlotWords * k] - 1, words[SlotWords * k + 1], words[SlotWords * k + 2], words[SlotWords * k + 3] != 0));
        uint nearestOpaque = under.Where(u => u.Opaque).Select(u => u.Depth).DefaultIfEmpty(uint.MaxValue).Min();
        int Layer((uint Id, uint Depth, uint Order, bool Opaque) u) => u.Opaque ? 1 : u.Depth <= nearestOpaque ? 0 : 2;
        return [.. under.OrderBy(Layer).ThenBy(u => u.Opaque ? u.Depth : 0).ThenByDescending(u => u.Order).ThenByDescending(u => u.Id).Select(u => u.Id)];
    }

    /// <summary>
    /// The inspected entity from the <see cref="Rows"/> outbox's words: its revision, its tags, and each component it has
    /// with its fields as text (whole numbers as such, the rest as floats); null when it isn't alive.
    /// </summary>
    public static SpinePicked? Read(SpinePlan plan, ReadOnlySpan<uint> read)
    {
        uint[] words = read.ToArray();
        int keyWords = plan.World.KeyWords;
        if (words.Length < 2 + keyWords || words[0] == 0)
            return null;
        bool Has(int kind) => ((words[2 + (kind >> 5)] >> (kind & 31)) & 1) != 0;
        var components = new List<(string, IReadOnlyList<SpinePickedField>)>();
        int at = 2 + keyWords;
        foreach (SpineComponentSlot c in plan.Components.OrderBy(c => c.Kind))
        {
            int stride = ((c.Stride + 15) & ~15) / 4;
            if (Has(c.Kind) && at + c.Stride / 4 <= words.Length)
            {
                uint[] row = words[at..(at + c.Stride / 4)];
                components.Add((c.Name, [.. c.Fields.OrderBy(f => f.Value.Offset).Select(f => Field(f.Key, row, f.Value))]));
            }
            at += stride;
        }
        return new SpinePicked(words[1], [.. plan.Tags.Where(t => Has(t.Kind)).Select(t => t.Name)], components);
    }

    private static SpinePickedField Field(string name, uint[] row, SpineFieldSlot f)
    {
        var parts = new List<string>();
        var numbers = new List<float>();
        for (int w = f.Offset / 4; w < (f.Offset + f.Size) / 4 && w < row.Length; w++)
        {
            if (f.Whole && f.Signed)
            {
                int number = unchecked((int)row[w]);
                numbers.Add(number);
                parts.Add(number.ToString());
            }
            else if (f.Whole)
            {
                numbers.Add(row[w]);
                parts.Add(row[w].ToString());
            }
            else
            {
                float number = BitConverter.UInt32BitsToSingle(row[w]);
                numbers.Add(number);
                parts.Add(number.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        return new SpinePickedField(name, parts.Count == 1 ? parts[0] : $"({string.Join(", ", parts)})", [.. numbers], f.Whole, f.Signed);
    }
}

/// <summary>An inspected component's field: its name, its value as text and as numbers (one a word), whether they are whole, and whether a whole number is signed.</summary>
public sealed record SpinePickedField(string Name, string Text, float[] Numbers, bool Whole, bool Signed = false);

/// <summary>An inspected entity (<see cref="SpinePick.Read"/>): its revision, tags, and components' fields as text.</summary>
public sealed record SpinePicked(uint Revision, IReadOnlyList<string> Tags, IReadOnlyList<(string Name, IReadOnlyList<SpinePickedField> Fields)> Components);
