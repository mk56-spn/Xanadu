using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Xanadu.GpuBridge;

/// <summary>Writes the fields of a <c>delivery</c> or a <c>request</c>'s <c>answer</c> block.</summary>
public sealed class DeliveryWriter
{
    internal readonly Dictionary<string, (byte[] Bytes, int Count, int Stride)> Fields = new(StringComparer.Ordinal);

    /// <summary>Sets a single-row field.</summary>
    public void Set<T>(string field, in T value) where T : unmanaged
    {
        int stride = Unsafe.SizeOf<T>();
        byte[] bytes = new byte[stride];
        MemoryMarshal.Write(bytes, in value);
        Fields[field] = (bytes, 1, stride);
    }

    /// <summary>Sets an array field.</summary>
    public void Set<T>(string field, ReadOnlySpan<T> rows) where T : unmanaged
    {
        int stride = Unsafe.SizeOf<T>();
        byte[] bytes = MemoryMarshal.AsBytes(rows).ToArray();
        Fields[field] = (bytes, rows.Length, stride);
    }
}

/// <summary>
/// Host side of XSlang's <c>delivery</c> and <c>request … answer …</c>: tracks sequence numbers, resends a delivery's
/// inboxes every frame until the GPU acknowledges its sequence number, and polls request outboxes once per sequence.
/// </summary>
internal sealed class DeliveryChannel
{
    private const string HeadPrefix = "_spineDelivHead_";
    private const string InPrefix = "_spineDelivIn_";
    private const string AckPrefix = "_spineDelivAck_";
    private const string ReqOutPrefix = "_spineReqOut_";

    private sealed class ActiveDelivery
    {
        public uint Seq;
        public Dictionary<string, (byte[] Bytes, int Count, int Stride)> Fields = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<string, ActiveDelivery> _deliveries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, uint> _handledRequests = new(StringComparer.Ordinal);

    public void Deliver(string name, Action<DeliveryWriter> write)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var writer = new DeliveryWriter();
        write(writer);
        if (!_deliveries.TryGetValue(name, out ActiveDelivery? active))
            _deliveries[name] = active = new ActiveDelivery();
        active.Seq = active.Seq == uint.MaxValue ? 1u : active.Seq + 1u;
        active.Fields = writer.Fields;
    }

    public void Answer(string name, uint seq, Action<DeliveryWriter> write)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (seq == 0u)
            return;
        var writer = new DeliveryWriter();
        write(writer);
        if (!_deliveries.TryGetValue(name, out ActiveDelivery? active))
            _deliveries[name] = active = new ActiveDelivery();
        active.Seq = seq;
        active.Fields = writer.Fields;
    }

    public bool TryTakeRequest<T>(GpuBridgeChannel bridge, string name, out uint seq, out T payload) where T : unmanaged
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ReadOnlySpan<byte> raw = bridge.ReadOutboxRaw(ReqOutPrefix + name);
        int payloadSize = Unsafe.SizeOf<T>();
        if (raw.Length < 4 + payloadSize)
        {
            seq = 0u;
            payload = default;
            return false;
        }
        uint s = MemoryMarshal.Read<uint>(raw);
        if (s == 0u || (_handledRequests.TryGetValue(name, out uint last) && last == s))
        {
            seq = 0u;
            payload = default;
            return false;
        }
        _handledRequests[name] = s;
        seq = s;
        payload = MemoryMarshal.Read<T>(raw.Slice(4, payloadSize));
        return true;
    }

    /// <summary>Resends every unacknowledged delivery into <paramref name="bridge"/>'s inboxes for the upcoming frame.</summary>
    public void StagePending(GpuBridgeChannel bridge)
    {
        Span<uint> head = stackalloc uint[4];
        foreach ((string name, ActiveDelivery active) in _deliveries)
        {
            if (active.Seq == 0u)
                continue;
            ReadOnlySpan<uint> ack = bridge.ReadOutbox(new OutboxId<uint>(AckPrefix + name));
            if (ack.Length > 0 && ack[0] == active.Seq)
                continue;
            head[0] = active.Seq;
            head[1] = 1u;
            head[2] = 0u;
            head[3] = 0u;
            MemoryMarshal.AsBytes(head).CopyTo(bridge.WriteRows(HeadPrefix + name, 1, 16));
            foreach ((string field, (byte[] bytes, int count, int stride)) in active.Fields)
            {
                Span<byte> dst = bridge.WriteRows($"{InPrefix}{name}_{field}", count, stride);
                bytes.AsSpan().CopyTo(dst);
            }
        }
    }
}
