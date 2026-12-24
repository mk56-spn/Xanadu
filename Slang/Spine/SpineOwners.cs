using System;
using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Which module each of a plan's declarations lives in (<see cref="SpineUnits"/>, or <see cref="SpineLink.Tools"/> for
/// the IDE's instrumentation, which toggles without touching any unit): a declaration by the folder of the file that
/// says it, the compiler's own in the base unit, a built-in change stream or an index beside its subject.
/// </summary>
internal sealed class SpineOwners
{
    private readonly SpineUnits _units;
    private readonly Dictionary<string, int> _components = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _tags = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _relations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _systems = new(StringComparer.Ordinal);

    public SpineOwners(SpineIr ir, SpineUnits units)
    {
        _units = units;
        foreach (SpineComponent c in ir.Components)
            _components[c.Name] = Of(c);
        foreach (SpineTag t in ir.Tags)
            _tags[t.Name] = _units.IndexOf(t.SourceLabel);
        foreach (SpinePrefab p in ir.Prefabs)
            _tags[p.Name] = _units.IndexOf(p.SourceLabel);
        foreach (SpineRelation r in ir.Relations)
            _relations[r.Name] = _units.IndexOf(r.SourceLabel);
        foreach (SpineDoll1System s in ir.Doll1Systems)
            _systems[s.Name] = _units.IndexOf(s.SourceLabel);
    }

    public SpineUnits Units => _units;

    /// <summary>The module owners in the order plan-wide numbers are given out: every unit, then the tools.</summary>
    public IEnumerable<int> Ranked => Enumerable.Range(0, _units.Order.Count).Append(SpineLink.Tools);

    /// <summary>Whether <paramref name="owner"/> is the engine's: the compiler's own, the tools, the library's folders. Every other unit is the game's.</summary>
    public bool IsEngine(int owner) => owner <= 0 || _units.Order[owner].Name.Split('+').All(XSlang.EngineModules.Has);

    /// <summary>An owner's place in <see cref="Ranked"/>.</summary>
    public int Rank(int owner) => owner == SpineLink.Tools ? _units.Order.Count : owner;

    public int Of(string label) => _units.IndexOf(label);

    /// <summary>A component's unit; the link and order components every plan has are the base unit's (it reads them).</summary>
    public int Of(SpineComponent c) => SpineLinks.FieldOf(c.Name) is not null ? 0 : _units.IndexOf(c.SourceLabel);

    public int Component(string name) => _components.GetValueOrDefault(name);

    /// <summary>A tag's or a prefab's unit.</summary>
    public int Tag(string name) => _tags.GetValueOrDefault(name);

    public int Relation(string name) => _relations.GetValueOrDefault(name);

    /// <summary>A system's unit (a list it keeps lives there too).</summary>
    public int System(string name) => _systems.GetValueOrDefault(name);

    /// <summary>An outbox the compiler made for the instrumentation or laps is the tools'; any other it made, the base unit's.</summary>
    public int Outbox(SpineOutbox o) =>
        o.SourceLabel.Length > 0 ? _units.IndexOf(o.SourceLabel) : o.Name is FrameRanges.List or AutoLaps.List ? SpineLink.Tools : 0;

    /// <summary>A stream's unit: a declared event's own, a built-in change stream its subject's.</summary>
    public int Event(SpineEventSlot e, IReadOnlyList<SpineEvent> declared) =>
        e.Change is null ? declared.FirstOrDefault(d => d.Name == e.Name) is { } d ? _units.IndexOf(d.SourceLabel) : 0
        : e.Subject is null ? 0
        : _components.TryGetValue(e.Subject, out int c) ? c
        : _tags.TryGetValue(e.Subject, out int t) ? t
        : _relations.GetValueOrDefault(e.Subject);

    /// <summary>An index's unit: its component's, or (a link relation's rows) its relation's.</summary>
    public int Index(SpineIndexSource source) =>
        source.Component is { } c ? Component(c) : Relation(source.Name);
}
