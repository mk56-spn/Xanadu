using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// The components and tags the CPU adds and removes by name until the next frame, sent as the plan's
/// <see cref="SpineCpuComponents"/> inboxes, which its first step plays back. A new plan starts with none waiting.
/// </summary>
internal sealed class SpineComponentWrites
{
    private static readonly InboxId<SpineCpuRecord> RecordsInbox = new(SpineCpuComponents.Records);
    private static readonly InboxId<uint> WordsInbox = new(SpineCpuComponents.Words);

    private readonly Dictionary<string, SpineComponentSlot> _components = new(System.StringComparer.Ordinal);
    private readonly Dictionary<string, uint> _tags = new(System.StringComparer.Ordinal);
    private readonly Dictionary<string, string> _looks = new(System.StringComparer.Ordinal);
    private readonly List<SpineCpuRecord> _records = [];
    private readonly List<uint> _words = [];
    private bool _loaded;
    private int _entities;

    public void Use(SpinePlan plan)
    {
        _components.Clear();
        _tags.Clear();
        _looks.Clear();
        foreach (SpineComponentSlot c in plan.Components)
            _components[c.Name] = c;
        Dictionary<string, string?> tagModules = new(System.StringComparer.Ordinal);
        foreach (SpineTagBit t in plan.Tags)
        {
            _tags[t.Name] = (uint)t.Kind;
            tagModules[t.Name] = t.Module;
        }
        foreach (SpinePrefabSlot p in plan.Prefabs)
        {
            _tags[p.Name] = p.Mark;
            tagModules[p.Name] = p.Module;
        }
        foreach (FragmentShaderEntry look in plan.Shaders.Fragments)
            if (look.PrimaryComponent is { } read && _components.TryGetValue(read, out SpineComponentSlot? c) && c.Module is { } module)
                _looks.TryAdd(module, read);
            else if (look.PrimaryTag is { } tag && tagModules.GetValueOrDefault(tag) is { } tagModule)
                _looks.TryAdd(tagModule, tag);
        _records.Clear();
        _words.Clear();
        _entities = plan.WorldEntities;
        _loaded = true;
    }

    public SpineValue Value(string component) => new(Component(component));

    public string? LookOf(string module) => _looks.GetValueOrDefault(module);

    public bool IsTag(string kind) => _tags.ContainsKey(kind);

    public void Add(int entity, SpineValue value) => Write(entity, value.Component, value.Bytes, value.Mask);

    public void Add(int entity, string kind, System.ReadOnlySpan<byte> bytes) => Write(entity, kind, bytes, default);

    /// <summary>A record and its words: the mask of words set (all of them with none given), then the value's words.</summary>
    private void Write(int entity, string kind, System.ReadOnlySpan<byte> bytes, System.ReadOnlySpan<uint> mask)
    {
        if (_tags.TryGetValue(Loaded(kind), out uint tag))
        {
            if (bytes.Length != 0)
                throw new System.ArgumentException($"Spine tag {kind} holds no value; {bytes.Length} bytes were given");
            _records.Add(new SpineCpuRecord(Id(entity), tag, SpineCpuRecord.Add, 0, 0));
            return;
        }

        SpineComponentSlot c = Component(kind);
        if (bytes.Length > c.Stride || bytes.Length % 4 != 0)
            throw new System.ArgumentException($"Spine component {kind} is {c.Stride} bytes; {bytes.Length} were given (whole words, at most its size)");
        int at = _words.Count, count = bytes.Length / 4;
        for (int m = 0; m < (count + 31) / 32; m++)
            _words.Add(mask.IsEmpty ? (count - m * 32 >= 32 ? ~0u : (1u << (count - m * 32)) - 1u) : mask[m]);
        foreach (uint word in MemoryMarshal.Cast<byte, uint>(bytes))
            _words.Add(word);
        _records.Add(new SpineCpuRecord(Id(entity), (uint)c.Kind, SpineCpuRecord.Add, (uint)at, (uint)(bytes.Length / 4)));
    }

    public void Remove(int entity, string kind)
    {
        uint k = _tags.TryGetValue(Loaded(kind), out uint tag) ? tag : (uint)Component(kind).Kind;
        _records.Add(new SpineCpuRecord(Id(entity), k, SpineCpuRecord.Remove, 0, 0));
    }

    /// <summary>Writes what waits into the bridge's inboxes for the coming frame; nothing when nothing waits.</summary>
    public void Send(IGpuBridge bridge)
    {
        if (_records.Count == 0)
            return;
        CollectionsMarshal.AsSpan(_records).CopyTo(bridge.WriteInbox(RecordsInbox, _records.Count));
        if (_words.Count > 0)
            CollectionsMarshal.AsSpan(_words).CopyTo(bridge.WriteInbox(WordsInbox, _words.Count));
        _records.Clear();
        _words.Clear();
    }

    private string Loaded(string kind) =>
        _loaded ? kind : throw new System.InvalidOperationException($"Spine: no plan is loaded to write {kind} into");

    private SpineComponentSlot Component(string name) =>
        _components.TryGetValue(Loaded(name), out SpineComponentSlot? c) ? c
            : throw new KeyNotFoundException($"Spine: the loaded plan has no component or tag {name}");

    private uint Id(int entity) =>
        entity >= 0 && entity < _entities ? (uint)entity
            : throw new System.ArgumentOutOfRangeException(nameof(entity), entity, $"Spine entity ids run 0 to {_entities - 1}");
}
