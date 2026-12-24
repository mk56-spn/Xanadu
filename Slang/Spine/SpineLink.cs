using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The plan-wide numbers (Docs/xslang/spine.md §9.6): a component's kind, a buffer's slot, a cap, a surface pool's first
/// id, a scalar's offset. Each is a named constant left open (a specialisation constant), so an entry compiles the same
/// whatever numbers the plan gives out, and one compiled for another plan is this one's too: the plan's own numbers are
/// written into the program once it is there (<see cref="SpirvConstants"/>).
/// </summary>
internal sealed class SpineLink
{
    /// <summary>The owners that aren't units (<see cref="SpineUnits"/>, numbered from 0).</summary>
    public const int Runtime = -1, Plan = -2, Tools = -3;
    private const int Loose = -4;

    /// <summary>The addresses' block as the source declares it, in lines: all a stage's uniform block may hold.</summary>
    public const int MostListLines = 256;

    /// <summary>The addresses' block as the plan's slots need it, in lines.</summary>
    public int ListLines { get; set; } = 1;

    /// <summary>One number: its name, its Slang type, and the part of the plan that declares it.</summary>
    private sealed record Constant(string Name, string Type, int Owner);

    /// <summary>A slot's link constant: <paramref name="what"/> says whose (<c>i</c> an inbox, <c>e</c> an event's rows, …).</summary>
    public static string Slot(string what, string name) => $"_spineSlot_{what}_{name}";

    /// <summary>A capacity's link constant (rows, or a sort's size).</summary>
    public static string Cap(string what, string name) => $"_spineCap_{what}_{name}";

    /// <summary>An ordinal's link constant: the number a cap error reports a stream or index by.</summary>
    public static string Ordinal(string what, string name) => $"_spineOrd_{what}_{name}";

    /// <summary>A component's kind's link constant.</summary>
    public static string Component(string name) => $"_spineCompBit_{name}";

    /// <summary>A tag's kind's link constant, or a prefab's mark's (<see cref="SpineKinds"/>).</summary>
    public static string Tag(string name) => $"_spineTagBit_{name}";

    /// <summary>The kind's link constant of a component, tag or prefab; null when the plan has none of that name.</summary>
    public static string? Kind(SpineSlots slots, string name) =>
        slots.Components.Any(c => c.Name == name) ? Component(name) : slots.BareNames.Contains(name) ? Tag(name) : null;

    /// <summary>The link constant of a step's place in the table of dispatch sizes.</summary>
    public static string Args(string step) => $"_spineArgsAt_{step}";

    private readonly List<Constant> _all = [];
    private readonly Dictionary<uint, ulong> _values = [];

    /// <summary>Adds a <c>uint</c> and returns its name.</summary>
    public string Uint(int owner, string name, long value) => Add(owner, name, "uint", (uint)value);

    /// <summary>Adds a <c>uint64_t</c> and returns its name.</summary>
    public string Uint64(int owner, string name, long value) => Add(owner, name, "uint64_t", (ulong)value);

    /// <summary>A compiled entry with the plan's numbers written in.</summary>
    public byte[] Settled(byte[] spirv) =>
        SpirvBlockLength.Set(SpirvConstants.Settle(spirv, _values), ListReach.Slot, (uint)ListLines);

    /// <summary>Adds a <c>uint</c> of no part of the plan's and returns what declares it.</summary>
    public string Open(string name, uint value)
    {
        Add(Loose, name, "uint", value);
        return Declaration(_all[^1]);
    }

    private static string Declaration(Constant c) => $"[vk::constant_id({Number(c.Name)})] const {c.Type} {c.Name} = 1;\n";

    private string Add(int owner, string name, string type, ulong value)
    {
        if (!_values.TryAdd(Number(name), value))
            throw new System.InvalidOperationException($"Spine: the link constant {name} is given twice, or its number is another's");
        _all.Add(new Constant(name, type, owner));
        return name;
    }

    /// <summary>What a program knows a constant by: made of its name (FNV-1a), so every plan's is the same.</summary>
    private static uint Number(string name)
    {
        uint hash = 2166136261;
        foreach (char c in name)
            hash = (hash ^ c) * 16777619;
        return hash & 0x7FFFFFFF;
    }

    /// <summary>What <paramref name="owner"/> owns, declared; the value written is never the one used.</summary>
    public string Declared(int owner)
    {
        var sb = new StringBuilder();
        foreach (Constant c in _all)
            if (c.Owner == owner)
                sb.Append(Declaration(c));
        return sb.ToString();
    }
}
