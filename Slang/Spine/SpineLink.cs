using System;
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

    /// <summary>The addresses' and the numbers' blocks, in lines of four words: all a stage's uniform block may hold.</summary>
    public const int Lines = SpinePlaces.Words / 4;

    private readonly Func<int, bool> _engine;
    private Dictionary<uint, int> _places = [];
    private int _placesOf = -1;
    private readonly List<(string Name, bool Wide)> _placed = [];

    /// <param name="engine">Whether an owner is the engine's: its numbers are read from the numbers' block.</param>
    public SpineLink(Func<int, bool>? engine = null) => _engine = engine ?? (_ => false);

    /// <summary>One number: its name, its Slang type, and the part of the plan that declares it.</summary>
    private sealed record Constant(string Name, string Type, int Owner);

    /// <summary>A slot's link constant: <paramref name="what"/> says whose (<c>i</c> an inbox, <c>e</c> an event's rows, …).</summary>
    public static string Slot(string what, string name) => $"_spineSlot_{what}_{name}";

    /// <summary>A capacity's link constant (rows, or a sort's size).</summary>
    public static string Cap(string what, string name) => $"_spineCap_{what}_{name}";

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
    public string Uint(int owner, string name, long value) => Uint(owner, name, value, _engine(owner));

    /// <summary>Adds a <c>uint</c>, one of the <paramref name="engine"/>'s whoever declares it, and returns its name.</summary>
    public string Uint(int owner, string name, long value, bool engine)
    {
        if (engine)
            _placed.Add((name, false));
        return Add(owner, name, "uint", (uint)value);
    }

    /// <summary>Adds a <c>uint</c> that is the same in every world its owner is in (a slot, a cap): it is written into the programs.</summary>
    public string Same(int owner, string name, long value) => Add(owner, name, "uint", (uint)value);

    /// <summary>Adds a <c>uint64_t</c> and returns its name.</summary>
    public string Uint64(int owner, string name, long value)
    {
        if (_engine(owner))
            _placed.Add((name, true));
        return Add(owner, name, "uint64_t", (ulong)value);
    }

    /// <summary>The words of the numbers added so far: more are added as entries are cut (<see cref="Open"/>).</summary>
    private Dictionary<uint, int> Places
    {
        get
        {
            lock (_placed)
            {
                if (_placesOf != _placed.Count)
                    (_places, _placesOf) = (SpinePlaces.Here.Of([], _placed).Words.ToDictionary(w => Number(w.Key), w => w.Value), _placed.Count);
                return _places;
            }
        }
    }

    /// <summary>The numbers' block as this plan fills it.</summary>
    public uint[] Numbers()
    {
        var words = new uint[SpinePlaces.Words];
        foreach ((string name, bool wide) in _placed)
            if (Places.TryGetValue(Number(name), out int at))
            {
                ulong value = _values[Number(name)];
                words[at] = (uint)value;
                if (wide)
                    words[at + 1] = (uint)(value >> 32);
            }
        return words;
    }

    /// <summary>A compiled entry with the game's numbers written in, and the engine's read from the numbers' block (set 3, as the source has the others).</summary>
    public byte[] Settled(byte[] spirv) => SpirvConstants.Settle(spirv, _values, Places, new SpirvNumberTable.Block(3, SpinePlan.NumbersUniform, Lines));

    private static string Declaration(Constant c) => $"[vk::constant_id({Number(c.Name)})] const {c.Type} {c.Name} = 1;\n";

    private string Add(int owner, string name, string type, ulong value)
    {
        if (!_values.TryAdd(Number(name), value))
            throw new InvalidOperationException($"Spine: the link constant {name} is given twice, or its number is another's");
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
