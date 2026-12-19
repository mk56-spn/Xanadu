using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Row strides read from the layout probe's SPIR-V (<see cref="SpirvLayouts"/>): the scalar layout
/// the GPU reads rows with through their device addresses, which the CPU's unmanaged rows must match.
/// </summary>
internal sealed record SpineLayouts(
    IReadOnlyList<SpineComponentSlot> Components,
    IReadOnlyList<SpineInboxSlot> Inboxes,
    IReadOnlyList<SpineOutboxSlot> Outboxes,
    IReadOnlyList<SpineListSlot> Lists,
    IReadOnlyList<SpineEventSlot> Events,
    IReadOnlyList<SpineRelationSlot> Relations,
    IReadOnlyList<SpineBufferSlot> Buffers,
    IReadOnlyList<SpineScalarSlot> Scalars,
    int ScalarBytes)
{
    /// <param name="scalars">The scalars' places, laid out by the compiler (<see cref="SpineUnitNumbers.Scalars"/>).</param>
    public static SpineLayouts Read(CompiledShader probe, SpineSlots slots, (List<SpineScalarSlot> Scalars, int Bytes) scalars)
    {
        SpirvLayouts spirv = SpirvLayouts.Read(probe.Spirv);
        int Stride(string kind, string name)
        {
            uint stride = spirv.PointerStride(SpineAbi.Probe(kind, name));
            return stride > 0 ? (int)stride
                : throw new System.InvalidOperationException($"Spine: no stride in the layout probe for {name} ({SpineAbi.Probe(kind, name)})");
        }

        return new SpineLayouts(
            [.. slots.Components.Select(c => c with { Stride = Stride("c", c.Name), Fields = Fields(spirv, c.Name) })],
            [.. slots.Inboxes.Select(i => i with { Stride = Stride("i", i.Name) })],
            [.. slots.Outboxes.Select(o => o with { Stride = Stride("o", o.Name) })],
            [.. slots.Lists.Select(l => l with { Stride = Stride("l", l.Name), Fields = Leaves(spirv, "l", l.Name) })],
            [.. slots.Events.Select(e => e with { Stride = Stride("e", e.RowType), Fields = Leaves(spirv, "e", e.RowType) })],
            [.. slots.Relations.Select(r => r with { Stride = Stride("r", r.Name), Fields = RelationFields(spirv, r), Leaves = Leaves(spirv, "r", r.Name) })],
            [.. slots.Buffers.Select(b => b with { Stride = Stride("b", b.Name), Fields = Leaves(spirv, "b", b.Name) })],
            scalars.Scalars,
            scalars.Bytes);
    }

    /// <summary>Where each of a component's fields sits in its row, by name: what the CPU writes a field by.</summary>
    private static Dictionary<string, SpineFieldSlot> Fields(SpirvLayouts spirv, string component) =>
        spirv.Wrapped(SpineAbi.Probe("c", component))
            .ToDictionary(f => f.Key, f => new SpineFieldSlot((int)f.Value.Offset, (int)f.Value.Size, f.Value.Whole, f.Value.Signed), System.StringComparer.Ordinal);

    /// <summary>A list's, pool's, event's or relation's row leaves (<see cref="SpirvLayouts.Leaves"/>), what DATA shows its rows by.</summary>
    private static Dictionary<string, SpineFieldSlot> Leaves(SpirvLayouts spirv, string kind, string name) =>
        spirv.Leaves(SpineAbi.Probe(kind, name))
            .ToDictionary(f => f.Key, f => new SpineFieldSlot((int)f.Value.Offset, (int)f.Value.Size, f.Value.Whole, f.Value.Signed), System.StringComparer.Ordinal);

    /// <summary>Where each field of a relation's value sits in its row, by name.</summary>
    private static Dictionary<string, SpineFieldSlot> RelationFields(SpirvLayouts spirv, SpineRelationSlot relation) =>
        spirv.WrappedMember(SpineAbi.Probe("r", relation.Name), "value")
            .ToDictionary(f => f.Key, f => new SpineFieldSlot((int)f.Value.Offset, (int)f.Value.Size, f.Value.Whole, f.Value.Signed), System.StringComparer.Ordinal);
}
