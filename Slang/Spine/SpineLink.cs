using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The plan-wide numbers (Docs/xslang/spine.md §9.6): a component's kind, a buffer's slot, a cap, a surface pool's first
/// id, a scalar's offset. Each is a named constant, so the code using one says the same whatever number the plan gives
/// out, and an entry's cache key holds only the numbers it reaches (<see cref="SpineParts"/>): one that moves elsewhere
/// in the plan doesn't touch it.
/// </summary>
internal sealed class SpineLink
{
    /// <summary>The owners that aren't units (<see cref="SpineUnits"/>, numbered from 0).</summary>
    public const int Runtime = -1, Plan = -2, Tools = -3;

    /// <summary>One number: its name, its Slang type, its value as Slang writes it, and the part of the plan that declares it.</summary>
    public sealed record Constant(string Name, string Type, string Value, int Owner);

    /// <summary>A slot's link constant: <paramref name="what"/> says whose (<c>i</c> an inbox, <c>e</c> an event's rows, …).</summary>
    public static string Slot(string what, string name) => $"_spineSlot_{what}_{name}";

    /// <summary>A capacity's link constant (rows, or a sort's size).</summary>
    public static string Cap(string what, string name) => $"_spineCap_{what}_{name}";

    /// <summary>An ordinal's link constant: the number a cap error reports a stream or index by.</summary>
    public static string Ordinal(string what, string name) => $"_spineOrd_{what}_{name}";

    private readonly List<Constant> _all = [];
    private readonly HashSet<string> _names = new(System.StringComparer.Ordinal);

    public IReadOnlyList<Constant> All => _all;

    /// <summary>Adds a <c>uint</c> and returns its name.</summary>
    public string Uint(int owner, string name, long value) => Add(owner, name, "uint", $"{(uint)value}u");

    /// <summary>Adds a <c>uint64_t</c> and returns its name.</summary>
    public string Uint64(int owner, string name, long value) => Add(owner, name, "uint64_t", $"{value}ull");

    private string Add(int owner, string name, string type, string value)
    {
        if (!_names.Add(name))
            throw new System.InvalidOperationException($"Spine: the link constant {name} is given twice");
        _all.Add(new Constant(name, type, value, owner));
        return name;
    }

    /// <summary>What <paramref name="owner"/> owns, declared.</summary>
    public string Declared(int owner)
    {
        var sb = new StringBuilder();
        foreach (Constant c in _all)
            if (c.Owner == owner)
                sb.Append("static const ").Append(c.Type).Append(' ').Append(c.Name).Append(" = ").Append(c.Value).AppendLine(";");
        return sb.ToString();
    }
}
