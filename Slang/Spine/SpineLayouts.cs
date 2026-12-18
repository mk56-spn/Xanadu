using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Row strides and scalar offsets read from the layout probe's SPIR-V (<see cref="SpirvLayouts"/>): the scalar layout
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
    public static SpineLayouts Read(CompiledShader probe, SpineSlots slots, IReadOnlyList<SpineUniform> uniforms)
    {
        SpirvLayouts spirv = SpirvLayouts.Read(probe.Spirv);
        int Stride(string kind, string name)
        {
            uint stride = spirv.PointerStride(SpineAbi.Probe(kind, name));
            return stride > 0 ? (int)stride
                : throw new System.InvalidOperationException($"Spine: no stride in the layout probe for {name} ({SpineAbi.Probe(kind, name)})");
        }

        List<SpineScalarSlot> scalars = [];
        int scalarBytes = 0;
        if (uniforms.Count > 0)
        {
            scalarBytes = (int)spirv.PointerStride("SpineScalars");
            Dictionary<string, (uint Offset, uint Size)> members = spirv.Members("SpineScalars");
            foreach (SpineUniform u in uniforms)
            {
                if (!members.TryGetValue(u.Name, out (uint Offset, uint Size) at))
                    throw new System.InvalidOperationException($"Spine: no offset in the layout probe for scalar {u.Name}");
                scalars.Add(new SpineScalarSlot(u.Name, u.Type, (int)at.Offset, (int)at.Size, SpineDefaults.Value(u.Attributes), SpineDefaults.Options(u.Attributes)));
            }
        }

        return new SpineLayouts(
            [.. slots.Components.Select(c => c with { Stride = Stride("c", c.Name), Fields = Fields(spirv, c.Name) })],
            [.. slots.Inboxes.Select(i => i with { Stride = Stride("i", i.Name) })],
            [.. slots.Outboxes.Select(o => o with { Stride = Stride("o", o.Name) })],
            [.. slots.Lists.Select(l => l with { Stride = Stride("l", l.Name) })],
            [.. slots.Events.Select(e => e with { Stride = Stride("e", e.RowType) })],
            [.. slots.Relations.Select(r => r with { Stride = Stride("r", r.Name), Fields = RelationFields(spirv, r) })],
            [.. slots.Buffers.Select(b => b with { Stride = Stride("b", b.Name) })],
            scalars,
            scalarBytes);
    }

    /// <summary>Where each of a component's fields sits in its row, by name: what the CPU writes a field by.</summary>
    private static Dictionary<string, SpineFieldSlot> Fields(SpirvLayouts spirv, string component) =>
        spirv.Wrapped(SpineAbi.Probe("c", component))
            .ToDictionary(f => f.Key, f => new SpineFieldSlot((int)f.Value.Offset, (int)f.Value.Size, f.Value.Whole, f.Value.Signed), System.StringComparer.Ordinal);

    /// <summary>Where each field of a relation's value sits in its row, by name.</summary>
    private static Dictionary<string, SpineFieldSlot> RelationFields(SpirvLayouts spirv, SpineRelationSlot relation) =>
        spirv.WrappedMember(SpineAbi.Probe("r", relation.Name), "value")
            .ToDictionary(f => f.Key, f => new SpineFieldSlot((int)f.Value.Offset, (int)f.Value.Size, f.Value.Whole, f.Value.Signed), System.StringComparer.Ordinal);
}
