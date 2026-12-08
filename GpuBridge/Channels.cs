namespace Xanadu.GpuBridge;

/// <summary>Typed channel descriptor: CPU ECS writes rows in, GPU ECS reads as an Inbox.</summary>
public readonly record struct InboxId<T>(string Name) where T : unmanaged;

/// <summary>Typed channel descriptor: GPU ECS emits rows, CPU ECS drains after fence completion.</summary>
public readonly record struct OutboxId<T>(string Name) where T : unmanaged;

/// <summary>One staged inbox upload for the upcoming GPU frame.</summary>
public readonly record struct StagedInbox(string Name, ReadOnlyMemory<byte> Bytes, int Count, int Stride);

/// <summary>One staged scalar uniform update for the upcoming GPU frame.</summary>
public readonly record struct StagedScalar(string Name, ReadOnlyMemory<byte> Bytes);

/// <summary>One staged 2D texture or 2D-array layer upload for the upcoming GPU frame.</summary>
public readonly record struct StagedTexture(string Name, int Layer, int LayerCount, ReadOnlyMemory<byte> Pixels, int Width, int Height);

/// <summary>
/// The sole interface CPU-side systems (UI, Logic, Screens, Tools) see for talking to the GPU ECS Spine.
/// </summary>
public interface IGpuBridge
{
    /// <summary>Reserves <paramref name="count"/> rows for <paramref name="id"/> in the upcoming frame.</summary>
    Span<T> WriteInbox<T>(InboxId<T> id, int count) where T : unmanaged;

    /// <summary>Stages a named scalar value (float, int, float4, etc.) for the upcoming frame.</summary>
    void SetScalar<T>(string name, in T value) where T : unmanaged;

    /// <summary>Stages raw RGBA/texel bytes for a named texture surface and layer (<paramref name="layerCount"/> &gt; 1 for a layered 2D array).</summary>
    void SetTexture(string name, int layer, ReadOnlySpan<byte> pixels, int width, int height, int layerCount = 1);

    /// <summary>Returns the set-4 bindless index (1..4095) assigned to <paramref name="name"/>, or 0 before it is uploaded.</summary>
    uint TextureIndex(string name);

    /// <summary>Reads rows emitted by the GPU for <paramref name="id"/> from the newest completed fence.</summary>
    ReadOnlySpan<T> ReadOutbox<T>(OutboxId<T> id) where T : unmanaged;

    /// <summary>The frame the outboxes <see cref="ReadOutbox{T}"/> returns were written in; -1 before any came back.</summary>
    long OutboxFrame { get; }

    /// <summary>Sample count for the built-in FinalFrame Surface (1 or 4).</summary>
    int FinalFrameSamples { get; set; }

    /// <summary>
    /// Ids the CPU ECS's mirrored entities use, <c>[0, n)</c> (Docs/xslang/spine.md §8.1): the GPU's <c>each entity</c>
    /// systems run over them and every GPU spawn. Their data arrives through inboxes an ingest system applies.
    /// </summary>
    int CpuEntities { get; set; }
}

/// <summary>
/// Backend side consumed exclusively by <c>Xanadu.Rendering</c>'s <c>SpineRunner</c>.
/// </summary>
public interface IGpuBridgeBackend
{
    int FinalFrameSamples { get; }

    int CpuEntities { get; }

    IReadOnlyList<StagedInbox> TakeStagedInboxes();
    IReadOnlyList<StagedScalar> TakeStagedScalars();
    IReadOnlyList<StagedTexture> TakeStagedTextures();

    void PublishOutbox(string name, ReadOnlySpan<byte> bytes, int count);

    /// <summary>Marks the outboxes just published as written in <paramref name="frame"/>.</summary>
    void PublishFrame(long frame);

    void PublishTextureIndex(string name, uint bindlessIndex);
}
