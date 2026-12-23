namespace Xanadu.GpuBridge;

/// <summary>Typed channel descriptor: CPU ECS writes rows in, GPU ECS reads as an Inbox.</summary>
public readonly record struct InboxId<T>(string Name) where T : unmanaged;

/// <summary>
/// Typed channel descriptor: GPU ECS emits rows, CPU ECS drains after fence completion. <paramref name="PerEntity"/>:
/// a row an entity, by id, of which the CPU reads only its own (<see cref="IGpuBridge.CpuEntities"/>).
/// </summary>
public readonly record struct OutboxId<T>(string Name, bool PerEntity = false) where T : unmanaged;

/// <summary>One staged inbox upload for the upcoming GPU frame.</summary>
public readonly record struct StagedInbox(string Name, ReadOnlyMemory<byte> Bytes, int Count, int Stride);

/// <summary>One staged scalar uniform update for the upcoming GPU frame.</summary>
public readonly record struct StagedScalar(string Name, ReadOnlyMemory<byte> Bytes);

/// <summary>One staged 2D texture or 2D-array layer upload for the upcoming GPU frame.</summary>
public readonly record struct StagedTexture(string Name, int Layer, int LayerCount, ReadOnlyMemory<byte> Pixels, int Width, int Height);

/// <summary>One staged fill of a <c>pool Buffer</c>: its bytes from the first row, laid out as the plan's rows.</summary>
public readonly record struct StagedBuffer(string Name, ReadOnlyMemory<byte> Bytes);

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

    /// <summary>
    /// Fills <c>pool Buffer</c> <paramref name="name"/> from its first row at the next frame, laid out as the plan's rows:
    /// rows past the bytes are zeroed, bytes past the buffer are cut. A pool the plan lacks is ignored.
    /// </summary>
    void SetBuffer(string name, ReadOnlySpan<byte> bytes);

    /// <summary>
    /// Asks for <c>pool Buffer</c> <paramref name="name"/>'s bytes (or a system-local list's, by its generated
    /// <c>system__name</c>) as they are after the next frame's work;
    /// <see cref="TakeBuffer"/> hands them over once the GPU has finished that frame.
    /// </summary>
    void RequestBuffer(string name);

    /// <summary>The bytes the last <see cref="RequestBuffer"/> for <paramref name="name"/> brought back, handed over once; null while none waits.</summary>
    byte[]? TakeBuffer(string name);

    /// <summary>
    /// Asks for image <paramref name="index"/> of <c>pool Surface</c> <paramref name="pool"/> as the next frame leaves it (a
    /// history pool's is the one that frame drew); <see cref="TakeSurface"/> hands it over once the GPU has finished that
    /// frame. One the plan lacks is ignored.
    /// </summary>
    void RequestSurface(string pool, int index);

    /// <summary>The image the last <see cref="RequestSurface"/> for <paramref name="pool"/> brought back, handed over once; null while none waits.</summary>
    SurfaceImage? TakeSurface(string pool);

    /// <summary>Reads rows emitted by the GPU for <paramref name="id"/> from the newest completed fence.</summary>
    ReadOnlySpan<T> ReadOutbox<T>(OutboxId<T> id) where T : unmanaged;

    /// <summary>Sends a numbered <c>delivery</c> to the GPU, automatically resending until the GPU acknowledges it.</summary>
    void Deliver(string name, Action<DeliveryWriter> write);

    /// <summary>Reads a new <c>request</c> from the GPU, once each; returns true when one arrived, with the number to <see cref="Answer"/> it by.</summary>
    bool TryTakeRequest<T>(string name, out uint seq, out T payload) where T : unmanaged;

    /// <summary>Answers the <c>request</c> taken as <paramref name="seq"/>, automatically resending until acknowledged; ignored once a newer request was taken or another world started.</summary>
    void Answer(string name, uint seq, Action<DeliveryWriter> write);

    /// <summary>The frame the outboxes <see cref="ReadOutbox{T}"/> returns were written in; -1 before any came back.</summary>
    long OutboxFrame { get; }

    /// <summary>Sample count for the built-in FinalFrame Surface (1 or 4).</summary>
    int FinalFrameSamples { get; set; }

    /// <summary>
    /// Ids the CPU ECS's mirrored entities use, <c>[0, n)</c>: the GPU's <c>each entity</c>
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

    /// <summary>
    /// The rows of an outbox of <paramref name="capacity"/> to copy back: none until something reads it, then every
    /// one, or the CPU entities' own for one read by entity (<see cref="OutboxId{T}.PerEntity"/>).
    /// </summary>
    int OutboxRows(string name, int capacity);

    /// <summary>Marks the outboxes just published as written in <paramref name="frame"/>.</summary>
    void PublishFrame(long frame);

    void PublishTextureIndex(string name, uint bindlessIndex);

    /// <summary>The buffer pool fills set since the last frame.</summary>
    IReadOnlyList<StagedBuffer> TakeStagedBuffers();

    /// <summary>The buffer pools asked for since the last frame, to copy back after this one.</summary>
    IReadOnlyList<string> TakeRequestedBuffers();

    /// <summary>Hands a buffer pool's bytes, copied back after the frame it was asked in, to <see cref="IGpuBridge.TakeBuffer"/>.</summary>
    void PublishBuffer(string name, ReadOnlySpan<byte> bytes);

    /// <summary>The surface pools' images asked for since the last frame, to copy back after this one.</summary>
    IReadOnlyList<(string Pool, int Index)> TakeRequestedSurfaces();

    /// <summary>Hands an image copied back after the frame it was asked in to <see cref="IGpuBridge.TakeSurface"/>.</summary>
    void PublishSurface(SurfaceImage image);
}
