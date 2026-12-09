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
    private readonly Dictionary<string, int> _tags = new(System.StringComparer.Ordinal);
    private readonly List<SpineCpuRecord> _records = [];
    private readonly List<uint> _words = [];
    private bool _loaded;
    private int _entities;

    public void Use(SpinePlan plan)
    {
        _components.Clear();
        _tags.Clear();
        foreach (SpineComponentSlot c in plan.Components)
            _components[c.Name] = c;
        foreach (SpineTagBit t in plan.Tags)
            _tags[t.Name] = t.Kind;
        _records.Clear();
        _words.Clear();
        _entities = plan.WorldEntities;
        _loaded = true;
    }

    public SpineValue Value(string component) => new(Component(component));

    public void Add(int entity, string kind, System.ReadOnlySpan<byte> bytes)
    {
        if (_tags.TryGetValue(Loaded(kind), out int tag))
        {
            if (bytes.Length != 0)
                throw new System.ArgumentException($"Spine tag {kind} holds no value; {bytes.Length} bytes were given");
            _records.Add(new SpineCpuRecord(Id(entity), (uint)tag, SpineCpuRecord.Add, 0, 0));
            return;
        }

        SpineComponentSlot c = Component(kind);
        if (bytes.Length > c.Stride || bytes.Length % 4 != 0)
            throw new System.ArgumentException($"Spine component {kind} is {c.Stride} bytes; {bytes.Length} were given (whole words, at most its size)");
        int at = _words.Count;
        foreach (uint word in MemoryMarshal.Cast<byte, uint>(bytes))
            _words.Add(word);
        _records.Add(new SpineCpuRecord(Id(entity), (uint)c.Kind, SpineCpuRecord.Add, (uint)at, (uint)(bytes.Length / 4)));
    }

    public void Remove(int entity, string kind)
    {
        int k = _tags.TryGetValue(Loaded(kind), out int tag) ? tag : Component(kind).Kind;
        _records.Add(new SpineCpuRecord(Id(entity), (uint)k, SpineCpuRecord.Remove, 0, 0));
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
