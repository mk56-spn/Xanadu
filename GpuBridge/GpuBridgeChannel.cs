using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Xanadu.GpuBridge;

/// <summary>
/// Concrete in-memory bridge between CPU ECS systems (<see cref="IGpuBridge"/>)
/// and the GPU Spine runner (<see cref="IGpuBridgeBackend"/>).
/// Reuses backing byte buffers per channel to avoid per-frame allocations in steady state.
/// </summary>
public sealed class GpuBridgeChannel : IGpuBridge, IGpuBridgeBackend
{
    private sealed class ByteSlot
    {
        public byte[] Buffer = [];
        public int ByteLength;
        public int Count;
        public int Stride;
        public bool Dirty;

        /// <summary>An outbox something reads, and whether by entity: it is copied back from then on.</summary>
        public bool Read, PerEntity;

        public Span<byte> Reserve(int byteLength, int count, int stride)
        {
            if (Buffer.Length < byteLength)
                Buffer = new byte[Math.Max(byteLength, Math.Max(64, Buffer.Length * 2))];
            ByteLength = byteLength;
            Count = count;
            Stride = stride;
            Dirty = true;
            return Buffer.AsSpan(0, byteLength);
        }
    }

    private sealed class TextureSlot
    {
        public byte[] Buffer = [];
        public int ByteLength;
        public int Width;
        public int Height;
        public int Layer;
        public int LayerCount = 1;
        public bool Dirty;
    }

    private readonly Dictionary<string, ByteSlot> _inboxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ByteSlot> _scalars = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Name, int Layer), TextureSlot> _textures = [];
    private readonly Dictionary<string, uint> _textureIndices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ByteSlot> _outboxes = new(StringComparer.Ordinal);

    private readonly BufferPoolChannel _buffers = new();
    private readonly SurfacePoolChannel _surfaces = new();
    private readonly DeliveryChannel _deliveries = new();
    private readonly List<StagedInbox> _stagedInboxes = [];
    private readonly List<StagedScalar> _stagedScalars = [];
    private readonly List<StagedTexture> _stagedTextures = [];

    private int _finalFrameSamples = 1;
    private long _worldFrom = long.MinValue;

    public int FinalFrameSamples
    {
        get => _finalFrameSamples;
        set
        {
            if (value is not (1 or 4))
                throw new ArgumentOutOfRangeException(nameof(value), value, "FinalFrameSamples must be 1 or 4.");
            _finalFrameSamples = value;
        }
    }

    public int CpuEntities
    {
        get => _cpuEntities;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _cpuEntities = value;
        }
    }

    private int _cpuEntities;

    public Span<T> WriteInbox<T>(InboxId<T> id, int count) where T : unmanaged =>
        MemoryMarshal.Cast<byte, T>(WriteRows(id.Name, count, Unsafe.SizeOf<T>()));

    /// <summary>
    /// Stages <paramref name="count"/> rows of <paramref name="stride"/> bytes for inbox <paramref name="name"/>, for rows
    /// laid out by a plan the CPU holds no type for (a material's lists, sent to its look's inboxes).
    /// </summary>
    public Span<byte> WriteRows(string name, int count, int stride)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stride);
        return GetOrAdd(_inboxes, name).Reserve(checked(count * stride), count, stride);
    }

    public void SetScalar<T>(string name, in T value) where T : unmanaged
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        int size = Unsafe.SizeOf<T>();
        ByteSlot slot = GetOrAdd(_scalars, name);
        Span<byte> raw = slot.Reserve(size, 1, size);
        MemoryMarshal.Write(raw, in value);
    }

    public void SetTexture(string name, int layer, ReadOnlySpan<byte> pixels, int width, int height, int layerCount = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(layer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(layerCount);

        var key = (name, layer);
        if (!_textures.TryGetValue(key, out TextureSlot? slot))
        {
            slot = new TextureSlot();
            _textures[key] = slot;
        }

        if (slot.Buffer.Length < pixels.Length)
            slot.Buffer = new byte[pixels.Length];
        pixels.CopyTo(slot.Buffer);
        slot.ByteLength = pixels.Length;
        slot.Width = width;
        slot.Height = height;
        slot.Layer = layer;
        slot.LayerCount = Math.Max(layerCount, layer + 1);
        slot.Dirty = true;
    }

    public uint TextureIndex(string name) =>
        _textureIndices.TryGetValue(name, out uint idx) ? idx : 0u;

    public ReadOnlySpan<T> ReadOutbox<T>(OutboxId<T> id) where T : unmanaged
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Name);
        ByteSlot slot = GetOrAdd(_outboxes, id.Name);
        slot.Read = true;
        slot.PerEntity = id.PerEntity;
        if (slot.ByteLength == 0)
            return [];

        int stride = Unsafe.SizeOf<T>();
        int usableBytes = (slot.ByteLength / stride) * stride;
        return MemoryMarshal.Cast<byte, T>(slot.Buffer.AsSpan(0, usableBytes));
    }

    public void Deliver(string name, Action<DeliveryWriter> write) => _deliveries.Deliver(name, write);

    public bool TryTakeRequest<T>(string name, out uint seq, out T payload) where T : unmanaged =>
        _deliveries.TryTakeRequest(this, name, out seq, out payload);

    public void Answer(string name, uint seq, Action<DeliveryWriter> write) => _deliveries.Answer(name, seq, write);

    /// <summary>
    /// Another world runs from <paramref name="frame"/> on, a new one or one restored from a snapshot: requests and
    /// acknowledgements written by earlier frames are ignored, also when they come back later.
    /// </summary>
    public void StartWorld(long frame)
    {
        _worldFrom = frame;
        _deliveries.StartWorld(this);
    }

    /// <summary>Drops the rows of every outbox whose name starts with <paramref name="prefix"/>; they go on being copied back.</summary>
    internal void ClearOutboxes(string prefix)
    {
        foreach ((string name, ByteSlot slot) in _outboxes)
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                slot.ByteLength = 0;
    }

    /// <summary>A request's or acknowledgement's row; empty until a frame of this world wrote one (<see cref="StartWorld"/>).</summary>
    internal ReadOnlySpan<byte> ReadDelivered(string name)
    {
        ByteSlot slot = GetOrAdd(_outboxes, name);
        slot.Read = true;
        return OutboxFrame < _worldFrom ? [] : slot.Buffer.AsSpan(0, slot.ByteLength);
    }

    public IReadOnlyList<StagedInbox> TakeStagedInboxes()
    {
        _deliveries.StagePending(this);
        _stagedInboxes.Clear();
        foreach ((string name, ByteSlot slot) in _inboxes)
        {
            if (!slot.Dirty) continue;
            slot.Dirty = false;
            _stagedInboxes.Add(new StagedInbox(name, slot.Buffer.AsMemory(0, slot.ByteLength), slot.Count, slot.Stride));
        }
        return _stagedInboxes;
    }

    public IReadOnlyList<StagedScalar> TakeStagedScalars()
    {
        _stagedScalars.Clear();
        foreach ((string name, ByteSlot slot) in _scalars)
        {
            if (!slot.Dirty) continue;
            slot.Dirty = false;
            _stagedScalars.Add(new StagedScalar(name, slot.Buffer.AsMemory(0, slot.ByteLength)));
        }
        return _stagedScalars;
    }

    public IReadOnlyList<StagedTexture> TakeStagedTextures()
    {
        _stagedTextures.Clear();
        foreach (((string name, int layer), TextureSlot slot) in _textures)
        {
            if (!slot.Dirty) continue;
            slot.Dirty = false;
            _stagedTextures.Add(new StagedTexture(name, layer, slot.LayerCount, slot.Buffer.AsMemory(0, slot.ByteLength), slot.Width, slot.Height));
        }
        return _stagedTextures;
    }

    public void PublishOutbox(string name, ReadOnlySpan<byte> bytes, int count)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        ByteSlot slot = GetOrAdd(_outboxes, name);
        int stride = count > 0 ? bytes.Length / count : 0;
        Span<byte> dst = slot.Reserve(bytes.Length, count, stride);
        bytes.CopyTo(dst);
        slot.Dirty = false;
    }

    public int OutboxRows(string name, int capacity) =>
        !_outboxes.TryGetValue(name, out ByteSlot? slot) || !slot.Read ? 0
        : slot.PerEntity ? Math.Min(capacity, CpuEntities)
        : capacity;

    public void SetBuffer(string name, ReadOnlySpan<byte> bytes) => _buffers.Set(name, bytes);

    public void RequestBuffer(string name) => _buffers.Request(name);

    public byte[]? TakeBuffer(string name) => _buffers.Take(name);

    public IReadOnlyList<StagedBuffer> TakeStagedBuffers() => _buffers.TakeStaged();

    public IReadOnlyList<string> TakeRequestedBuffers() => _buffers.TakeRequested();

    public void PublishBuffer(string name, ReadOnlySpan<byte> bytes) => _buffers.Publish(name, bytes);

    public void RequestSurface(string pool, int index) => _surfaces.Request(pool, index);

    public SurfaceImage? TakeSurface(string pool) => _surfaces.Take(pool);

    public IReadOnlyList<(string Pool, int Index)> TakeRequestedSurfaces() => _surfaces.TakeRequested();

    public void PublishSurface(SurfaceImage image) => _surfaces.Publish(image);

    public long OutboxFrame { get; private set; } = -1;

    public void PublishFrame(long frame) => OutboxFrame = frame;

    public void PublishTextureIndex(string name, uint bindlessIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _textureIndices[name] = bindlessIndex;
    }

    private static ByteSlot GetOrAdd(Dictionary<string, ByteSlot> map, string name)
    {
        if (!map.TryGetValue(name, out ByteSlot? slot))
        {
            slot = new ByteSlot();
            map[name] = slot;
        }
        return slot;
    }
}
