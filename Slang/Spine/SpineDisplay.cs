using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The readable names a package-compiled plan shows the CPU and the IDE: each emitted <c>_xsp_…</c> name maps back to
/// the name written in the source, qualified by its module when two packages declare the same name in one program.
/// Generated identifiers that embed an emitted name (<c>Added&lt;…&gt;</c>, a sort step) are rewritten in place.
/// </summary>
internal sealed class SpineDisplay
{
    private readonly Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _plain = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _lists = new(StringComparer.Ordinal);

    public bool Empty => _exact.Count == 0;

    public static SpineDisplay Of(SpineIr ir)
    {
        var display = new SpineDisplay();
        foreach ((string emitted, PackageNameRef name) in ir.Names)
        {
            display._plain[emitted] = name.Name;
            display._exact[emitted] = name.Name;
        }
        foreach (IGrouping<string, KeyValuePair<string, PackageNameRef>> same in ir.Names.GroupBy(pair => pair.Value.Name))
        {
            if (same.Count() < 2)
                continue;
            foreach ((string emitted, PackageNameRef name) in same)
                display._exact[emitted] = $"{name.Module}.{name.Name}";
        }
        foreach (SpineDoll1System system in ir.Doll1Systems)
            foreach (SpineLocalList list in system.Lists)
                display._lists[list.Global] = $"{display.Exact(system.Name)}__{list.Name}";
        return display;
    }

    /// <summary>A top-level name (system, component, tag, event, relation, pool, inbox, outbox, scalar…) as shown.</summary>
    public string Exact(string value)
    {
        if (_exact.TryGetValue(value, out string? found))
            return found;
        if (_plain.TryGetValue(value, out found))
            return found;
        return value.Contains("_xsp_", StringComparison.Ordinal) ? Rewrite(value, _exact) : value;
    }

    /// <summary>A list slot's generated name (<c>system__list</c>) as shown.</summary>
    public string ListName(string value) =>
        _lists.TryGetValue(value, out string? found) ? found : Exact(value);

    /// <summary>A display string that may embed emitted names (<c>Added&lt;Health&gt;</c>, a sort step's name).</summary>
    public string Text(string value)
    {
        if (Empty || value.Length == 0)
            return value;
        if (_exact.ContainsKey(value))
            return _exact[value];
        var built = new StringBuilder(value.Length);
        int i = 0;
        while (i < value.Length)
        {
            char c = value[i];
            if (!(char.IsLetterOrDigit(c) || c == '_'))
            {
                built.Append(c);
                i++;
                continue;
            }
            int start = i;
            while (i < value.Length && (char.IsLetterOrDigit(value[i]) || value[i] == '_'))
                i++;
            string token = value[start..i];
            built.Append(_exact.TryGetValue(token, out string? found) ? found : token.Contains("_xsp_", StringComparison.Ordinal) ? Rewrite(token, _exact) : token);
        }
        return built.ToString();
    }

    public string? TextOrNull(string? value) => value is null ? null : Text(value);

    /// <summary>Replaces every <c>_xsp_…</c> identifier inside <paramref name="text"/> with its readable name.</summary>
    private static string Rewrite(string text, IReadOnlyDictionary<string, string> map)
    {
        var built = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            int at = text.IndexOf("_xsp_", i, StringComparison.Ordinal);
            if (at < 0)
            {
                built.Append(text.AsSpan(i));
                break;
            }
            built.Append(text.AsSpan(i, at - i));
            int end = at;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                end++;
            string token = text[at..end];
            if (map.TryGetValue(token, out string? known))
                built.Append(known);
            else
            {
                // A generated name with a suffix after the declaration's: find the longest emitted prefix.
                string? match = map.Keys.Where(key => token.StartsWith(key, StringComparison.Ordinal)).OrderByDescending(key => key.Length).FirstOrDefault();
                built.Append(match is null ? token : map[match] + token[match.Length..]);
            }
            i = end;
        }
        return built.ToString();
    }

    /// <summary>A step's name (including generated sort/index steps that embed a declaration's name).</summary>
    public string StepName(string name) => Text(name);

    public IReadOnlyList<SpineComponentSlot> Components(IReadOnlyList<SpineComponentSlot> slots) =>
        [.. slots.Select(c => c with { Name = Exact(c.Name), IndexValueType = TextOrNull(c.IndexValueType) })];

    public IReadOnlyList<SpineTagBit> Tags(IReadOnlyList<SpineTagBit> slots) =>
        [.. slots.Select(t => t with { Name = Exact(t.Name) })];

    public IReadOnlyList<SpinePrefabSlot> Prefabs(IReadOnlyList<SpinePrefabSlot> slots) =>
        [.. slots.Select(p => p with { Name = Exact(p.Name) })];

    public IReadOnlyList<SpineInboxSlot> Inboxes(IReadOnlyList<SpineInboxSlot> slots) =>
        [.. slots.Select(i => i with { Name = Exact(i.Name), Type = Exact(i.Type) })];

    public IReadOnlyList<SpineOutboxSlot> Outboxes(IReadOnlyList<SpineOutboxSlot> slots) =>
        [.. slots.Select(o => o with { Name = Exact(o.Name), Type = Exact(o.Type) })];

    public IReadOnlyList<SpineListSlot> Lists(IReadOnlyList<SpineListSlot> slots) =>
        [.. slots.Select(l => l with { Name = ListName(l.Name), Type = Exact(l.Type) })];

    public IReadOnlyList<SpineEventSlot> Events(IReadOnlyList<SpineEventSlot> slots) =>
        [.. slots.Select(e => e with { Name = Text(e.Name), Subject = TextOrNull(e.Subject) })];

    public IReadOnlyList<SpineRelationSlot> Relations(IReadOnlyList<SpineRelationSlot> slots) =>
        [.. slots.Select(r => r with { Name = Exact(r.Name), KeyType = Exact(r.KeyType) })];

    public IReadOnlyList<SpineIndexSlot> Indexes(IReadOnlyList<SpineIndexSlot> slots) =>
        [.. slots.Select(i => i with { Name = Exact(i.Name), ValueType = Exact(i.ValueType) })];

    public IReadOnlyList<SpineScalarSlot> Scalars(IReadOnlyList<SpineScalarSlot> slots) =>
        [.. slots.Select(s => s with { Name = Exact(s.Name), Type = Exact(s.Type) })];

    public IReadOnlyList<SpineSurfacePool> SurfacePools(IReadOnlyList<SpineSurfacePool> pools) =>
        [.. pools.Select(p => p with { Name = Exact(p.Name), After = p.After is null ? null : [.. p.After.Select(Exact)] })];

    public IReadOnlyList<SpineBufferSlot> Buffers(IReadOnlyList<SpineBufferSlot> slots) =>
        [.. slots.Select(b => b with { Name = Exact(b.Name), Type = Exact(b.Type) })];

    public Dictionary<string, SpineUses> Uses(IReadOnlyDictionary<string, SpineUses> uses)
    {
        var converted = new Dictionary<string, SpineUses>(uses.Count, StringComparer.Ordinal);
        foreach ((string key, SpineUses value) in uses)
            converted[StepName(key)] = new SpineUses(value.Module, [.. value.Reads.Select(Text)], [.. value.Writes.Select(Text)]);
        return converted;
    }

    public IReadOnlyList<Doll1Step> Steps(IReadOnlyList<Doll1Step> steps) =>
        [.. steps.Select(s => s with { Name = StepName(s.Name), Path = TextOrNull(s.Path) })];

    public ShaderRegistry Shaders(ShaderRegistry registry) => new(
        [.. registry.Geometry.Select(g => g with { Name = Exact(g.Name) })],
        [.. registry.Corners.Select(c => c with { Name = Exact(c.Name) })],
        [.. registry.Fragments.Select(f => f with { Name = Exact(f.Name), PrimaryComponent = TextOrNull(f.PrimaryComponent), PrimaryTag = TextOrNull(f.PrimaryTag) })],
        registry.Pairs);
}
