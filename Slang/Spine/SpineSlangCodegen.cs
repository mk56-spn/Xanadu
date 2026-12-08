using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Emits unified Slang source from typed <see cref="SpineIr"/> using <see cref="SpineAbi"/>,
/// <see cref="SpineBodyLowerer"/> and <see cref="SpineDispatch"/> (zero regex passes).
/// </summary>
internal static class SpineSlangCodegen
{
    public sealed record EmittedEntry(string EntryPoint, string Stage, string Suffix, string Name, int Index);

    public sealed record EmittedModule(
        string SharedHeader,
        SpineSlots Slots,
        IReadOnlyList<EmittedEntry> ComputeEntries,
        IReadOnlyList<EmittedEntry> MeshEntries,
        IReadOnlyList<EmittedEntry> FragmentEntries,
        IReadOnlyList<EmittedEntry> VertexEntries,
        IReadOnlyList<SpineDispatch> Dispatches);

    public const string InitEntry = "_spine_init";
    public const string LayoutEntry = "_spine_layout";
    public const string PrepEntry = "_spine_prep";
    public const string SortEntry = "_spine_sort";
    public const string QuadEntry = "_spine_quad";

    public static string MainEntry(string system) => $"_spine_d1_{system}";
    public static string ArgsEntry(string system) => $"_spine_args_{system}";
    public static string CornerEntry(string system) => $"_spine_d2c_{system}";

    public static EmittedModule EmitAll(SpineIr ir, SpineInstrumentation? instrumentation = null, bool ambient = false)
    {
        SpineSlots slots = AssignSlots(ir);
        string header = SpineAbi.BuildHeader(ir, slots, ambient) + SpineRuntimeCodegen.Shared() + SpineInstrumentation.Header(instrumentation) + SpineLaps.Header();
        var names = new SpineNames(slots);

        List<EmittedEntry> compute =
        [
            new(InitEntry, "compute", SpineRuntimeCodegen.Init(ir), InitEntry, -1),
            new(LayoutEntry, "compute", SpineRuntimeCodegen.LayoutProbe(ir, slots), LayoutEntry, -1),
            new(PrepEntry, "compute", SpineRuntimeCodegen.Prep(ir, slots), PrepEntry, -1),
            new(SortEntry, "compute", SpineRuntimeCodegen.Sort(), SortEntry, -1),
        ];

        List<SpineDispatch> dispatches = [];
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
        {
            SpineDoll1System sys = ir.Doll1Systems[i];
            SpineDispatch dispatch = SpineDispatch.Of(sys, i, names);
            dispatches.Add(dispatch);
            compute.Add(new EmittedEntry(MainEntry(sys.Name), "compute", EmitDoll1Entry(sys, dispatch, slots, names), sys.Name, i));
            if (dispatch.ArgsSuffix is { } args)
                compute.Add(new EmittedEntry(ArgsEntry(sys.Name), "compute", args, sys.Name, i));
        }

        List<EmittedEntry> mesh = [];
        for (int i = 0; i < ir.GeometrySystems.Count; i++)
        {
            SpineGeometrySystem sys = ir.GeometrySystems[i];
            string entry = $"_spine_d2_{sys.Name}";
            mesh.Add(new EmittedEntry(entry, "mesh", SpineDrawCodegen.Doll2(sys, entry, i, slots, names), sys.Name, i));
        }

        List<EmittedEntry> fragment = [];
        for (int i = 0; i < ir.FragmentSystems.Count; i++)
        {
            SpineFragmentSystem sys = ir.FragmentSystems[i];
            string entry = $"_spine_d3_{sys.Name}";
            fragment.Add(new EmittedEntry(entry, "fragment", SpineDrawCodegen.Doll3(sys, entry, slots, names, instrumentation), sys.Name, i));
        }

        List<EmittedEntry> vertex = [new(QuadEntry, "vertex", SpineRuntimeCodegen.QuadVertex(slots.Components.Any(c => c.Name == DrawBounds.Rect)), QuadEntry, -1)];
        for (int i = 0; i < ir.CornerSystems.Count; i++)
        {
            SpineCornerSystem sys = ir.CornerSystems[i];
            string entry = CornerEntry(sys.Name);
            vertex.Add(new EmittedEntry(entry, "vertex", SpineDrawCodegen.Corner(sys, entry, slots, names), sys.Name, i));
        }
        return new EmittedModule(header, slots, compute, mesh, fragment, vertex, dispatches);
    }

    /// <summary>BDA slots, presence kinds and CPU-known capacities; strides stay 0 until reflection reads them.</summary>
    private static SpineSlots AssignSlots(SpineIr ir)
    {
        var constants = new SpineConstants(ir.Helpers);
        int next = SpinePlan.FirstUserSlot;

        List<SpineComponentSlot> components = [];
        for (int i = 0; i < ir.Components.Count; i++)
            components.Add(new SpineComponentSlot(ir.Components[i].Name, i, next++, 0));

        List<SpineTagBit> tags = [];
        for (int i = 0; i < ir.Tags.Count; i++)
            tags.Add(new SpineTagBit(ir.Tags[i].Name, components.Count + i));

        List<SpineInboxSlot> inboxes = [];
        for (int i = 0; i < ir.Inboxes.Count; i++)
            inboxes.Add(new SpineInboxSlot(ir.Inboxes[i].Name, ir.Inboxes[i].Type, next++, 0, i));

        List<SpineOutboxSlot> outboxes = [];
        foreach (SpineOutbox ob in ir.Outboxes)
        {
            int rows = (int)Math.Clamp(constants.Evaluate(ob.CapacityExpr) ?? 1024, 1, int.MaxValue);
            outboxes.Add(new SpineOutboxSlot(ob.Name, ob.Type, next++, 0, rows, ob.HostSized));
        }

        List<SpineListSlot> lists = [];
        foreach (SpineLocalList list in ir.Lists)
        {
            long rows = constants.Evaluate(list.Capacity)
                ?? throw new XsError(list.System, 0, $"system {list.System}: list {list.Name}'s capacity '{list.Capacity}' isn't a whole-number constant");
            lists.Add(new SpineListSlot(list.Global, list.Type, next++, 0, (int)Math.Clamp(rows, 1, int.MaxValue)));
        }

        return new SpineSlots(components, tags, inboxes, outboxes, lists, Math.Max(next, SpinePlan.FirstUserSlot));
    }

    private static string EmitDoll1Entry(SpineDoll1System sys, SpineDispatch dispatch, SpineSlots slots, SpineNames names)
    {
        var sb = new StringBuilder();
        (string hoisted, string body) = HoistGroupShared(sys.BodyText);
        if (hoisted.Length > 0)
            sb.AppendLine(hoisted);

        sb.AppendLine($"[shader(\"compute\")] [numthreads({dispatch.GroupSizeX}, {dispatch.GroupSizeY}, 1)]");
        sb.AppendLine($"void {MainEntry(sys.Name)}(uint3 _tid : SV_DispatchThreadID, uint3 _gid : SV_GroupThreadID, uint3 _wg : SV_GroupID)");
        sb.AppendLine("{");
        sb.AppendLine(SpineAbi.Enter);
        sb.AppendLine(SpineLaps.Begin(sys.Name));

        if (sys.Repeat is { } rep)
            sb.AppendLine($"    uint {rep.Round} = _spineFrame.round;");
        foreach (SpineLocalList list in sys.Lists)
            sb.AppendLine($"    {list.Type}* {list.Name} = _spineList_{list.Global}();");

        switch (sys.Domain)
        {
            case OnceDomain:
                sb.AppendLine("    if (_tid.x != 0u) return;");
                break;
            case EntityDomain ed:
                sb.AppendLine("    if (_tid.x >= _spineLiveEnd()) return;");
                sb.AppendLine($"    Entity {ed.Entity} = {{ _tid.x, 1u }};");
                foreach (Column col in ed.Columns)
                {
                    if (slots.Components.FirstOrDefault(c => c.Name == col.Type) is not { } slot)
                        continue;
                    if (col.Access == Access.Out)
                    {
                        sb.AppendLine($"    {col.Type} {col.Name} = ({col.Type})0;");
                        continue;
                    }

                    sb.AppendLine($"    if (!_spineHasBit({ed.Entity}, {slot.Kind}u)) return;");
                    sb.AppendLine(col.Access == Access.In
                        ? $"    {col.Type} {col.Name} = _spineRead_{col.Type}({ed.Entity});"
                        : $"    {col.Type} {col.Name} = _spineComp_{col.Type}()[{ed.Entity}.id];");
                }
                foreach (string w in ed.With)
                    if (slots.Tags.Any(t => t.Name == w))
                        sb.AppendLine($"    if (!_spineHasBit({ed.Entity}, _spineTagBit_{w})) return;");
                foreach (string wo in ed.Without)
                    if (slots.Tags.Any(t => t.Name == wo) || slots.Components.Any(c => c.Name == wo))
                        sb.AppendLine($"    if (_spineHasBit({ed.Entity}, {(slots.Tags.Any(t => t.Name == wo) ? "_spineTagBit_" : "_spineCompBit_")}{wo})) return;");
                break;
            case IndexDomain idx:
                sb.AppendLine($"    uint {idx.Index} = _tid.x;");
                if (!idx.Groups)
                    sb.AppendLine($"    if ({idx.Index} >= uint({SpineBodyLowerer.LowerExpression(idx.Count, names)})) return;");
                break;
            case PixelDomain px:
                sb.AppendLine($"    if (any(float2(_tid.xy) >= screenSize)) return;");
                sb.AppendLine($"    SpinePixelInput {px.Pixel}; {px.Pixel}.at = _tid.xy; {px.Pixel}.value = float4(0.0, 0.0, 0.0, 1.0);");
                break;
        }

        sb.AppendLine(SpineBodyLowerer.Lower(body, slots.Components, slots.Tags, isFragment: false, names: names));

        if (sys.Domain is EntityDomain edOut)
        {
            foreach (Column col in edOut.Columns)
                if (col.Access is Access.Out or Access.InOut && slots.Components.FirstOrDefault(c => c.Name == col.Type) is { } written)
                {
                    sb.AppendLine($"    _spineComp_{col.Type}()[{edOut.Entity}.id] = {col.Name};");
                    if (col.Access == Access.Out)
                        sb.AppendLine($"    _spineSetBit({edOut.Entity}, {written.Kind}u);");
                }
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static (string Hoisted, string Body) HoistGroupShared(string raw)
    {
        if (!raw.Contains("groupshared", StringComparison.Ordinal))
            return ("", raw);

        var hoisted = new StringBuilder();
        var body = new StringBuilder(raw.Length);
        int pos = 0;
        while (pos < raw.Length)
        {
            int idx = raw.IndexOf("groupshared ", pos, StringComparison.Ordinal);
            if (idx < 0)
            {
                body.Append(raw.AsSpan(pos));
                break;
            }
            body.Append(raw.AsSpan(pos, idx - pos));
            int semi = raw.IndexOf(';', idx);
            if (semi < 0)
            {
                body.Append(raw.AsSpan(idx));
                break;
            }
            hoisted.AppendLine(raw.Substring(idx, semi - idx + 1));
            pos = semi + 1;
        }
        return (hoisted.ToString(), body.ToString());
    }
}

/// <summary>The names body lowering rewrites: inbox counts (<c>rows.count</c>) and other systems' lists (<c>system.list</c>).</summary>
internal sealed class SpineNames
{
    public SpineNames(SpineSlots slots)
    {
        foreach (SpineInboxSlot inbox in slots.Inboxes)
            Inboxes.Add(inbox.Name);
        foreach (SpineListSlot list in slots.Lists)
            Lists.Add(list.Name);
    }

    public HashSet<string> Inboxes { get; } = new(StringComparer.Ordinal);

    /// <summary>Every list by its generated name, <c>system__list</c>.</summary>
    public HashSet<string> Lists { get; } = new(StringComparer.Ordinal);
}
