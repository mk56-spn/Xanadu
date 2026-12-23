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
/// A new world counts its requests from 1 again (<see cref="StartWorld"/>): the host is handed a ticket instead of the
/// GPU's number, so an answer that was still being made for the world before is dropped.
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
    private readonly Dictionary<string, ActiveDelivery> _answers = new(StringComparer.Ordinal);
    /// <summary>The last request taken of each name: the GPU's number for it and the host's.</summary>
    private readonly Dictionary<string, (uint Seq, uint Ticket)> _taken = new(StringComparer.Ordinal);
    private uint _tickets;

    /// <summary>
    /// Forgets the requests of the world before and their answers. The latest of each delivery stays: with no
    /// acknowledgement from the new world yet, it is sent again.
    /// </summary>
    public void StartWorld(GpuBridgeChannel bridge)
    {
        _taken.Clear();
        _answers.Clear();
        bridge.ClearOutboxes(ReqOutPrefix);
        bridge.ClearOutboxes(AckPrefix);
    }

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

    public void Answer(string name, uint ticket, Action<DeliveryWriter> write)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_taken.TryGetValue(name, out var taken) || taken.Ticket != ticket)
            return;
        var writer = new DeliveryWriter();
        write(writer);
        _answers[name] = new ActiveDelivery { Seq = taken.Seq, Fields = writer.Fields };
    }

    public bool TryTakeRequest<T>(GpuBridgeChannel bridge, string name, out uint ticket, out T payload) where T : unmanaged
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ticket = 0u;
        payload = default;
        ReadOnlySpan<byte> raw = bridge.ReadDelivered(ReqOutPrefix + name);
        int payloadSize = Unsafe.SizeOf<T>();
        if (raw.Length < 4 + payloadSize)
            return false;
        uint seq = MemoryMarshal.Read<uint>(raw);
        if (seq == 0u || (_taken.TryGetValue(name, out var last) && last.Seq == seq))
            return false;
        _tickets = _tickets == uint.MaxValue ? 1u : _tickets + 1u;
        _taken[name] = (seq, _tickets);
        ticket = _tickets;
        payload = MemoryMarshal.Read<T>(raw.Slice(4, payloadSize));
        return true;
    }

    /// <summary>The number the world last acknowledged; 0 before it has any.</summary>
    private static uint Acknowledged(GpuBridgeChannel bridge, string name)
    {
        ReadOnlySpan<byte> raw = bridge.ReadDelivered(AckPrefix + name);
        return raw.Length < 4 ? 0u : MemoryMarshal.Read<uint>(raw);
    }

    /// <summary>Resends every unacknowledged delivery and answer into <paramref name="bridge"/>'s inboxes for the upcoming frame.</summary>
    public void StagePending(GpuBridgeChannel bridge)
    {
        Stage(bridge, _deliveries);
        Stage(bridge, _answers);
    }

    private static void Stage(GpuBridgeChannel bridge, Dictionary<string, ActiveDelivery> pending)
    {
        Span<uint> head = stackalloc uint[4];
        foreach ((string name, ActiveDelivery active) in pending)
        {
            if (Acknowledged(bridge, name) == active.Seq)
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
