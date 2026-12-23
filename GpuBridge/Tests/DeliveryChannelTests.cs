using System;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.GpuBridge;

namespace Xanadu.GpuBridge.Tests;

[TestFixture]
public sealed class DeliveryChannelTests
{
    [Test]
    public void DeliveryResendsUntilAcknowledgedThenStops()
    {
        var bridge = new GpuBridgeChannel();
        bridge.Deliver("Output", w =>
        {
            w.Set("lines", new uint[] { 10, 20, 30 }.AsSpan());
            w.Set("count", 3u);
        });

        // Frame 1: staged with seq 1
        var staged1 = bridge.TakeStagedInboxes();
        Assert.That(staged1.Any(s => s.Name == "_spineDelivHead_Output"), Is.True);
        Assert.That(staged1.Any(s => s.Name == "_spineDelivIn_Output_lines" && s.Count == 3), Is.True);
        Assert.That(staged1.Any(s => s.Name == "_spineDelivIn_Output_count" && s.Count == 1), Is.True);

        // Frame 2 (no ack yet): still resends
        var staged2 = bridge.TakeStagedInboxes();
        Assert.That(staged2.Any(s => s.Name == "_spineDelivHead_Output"), Is.True);

        // GPU acknowledges seq 1
        uint ack = 1u;
        bridge.PublishOutbox("_spineDelivAck_Output", MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref ack, 1)), 1);

        // Frame 3: stops resending
        var staged3 = bridge.TakeStagedInboxes();
        Assert.That(staged3.Any(s => s.Name == "_spineDelivHead_Output"), Is.False);
    }

    [Test]
    public void RequestIsTakenOncePerSequenceAndAnsweredUntilAck()
    {
        var bridge = new GpuBridgeChannel();
        uint[] reqRow = [1u, 42u, 99u]; // seq=1, keyLo=42, keyHi=99
        bridge.PublishOutbox("_spineReqOut_OpenMap", MemoryMarshal.AsBytes(reqRow.AsSpan()), 1);

        Assert.That(bridge.TryTakeRequest<(uint Lo, uint Hi)>("OpenMap", out uint seq, out var payload), Is.True);
        Assert.That(seq, Is.EqualTo(1u));
        Assert.That(payload, Is.EqualTo((42u, 99u)));

        // Polling again for the same seq returns false
        Assert.That(bridge.TryTakeRequest<(uint Lo, uint Hi)>("OpenMap", out _, out _), Is.False);

        // Answering sends with seq 1 until acked
        bridge.Answer("OpenMap", seq, w => w.Set("found", 1u));
        Assert.That(bridge.TakeStagedInboxes().Any(s => s.Name == "_spineDelivIn_OpenMap_found"), Is.True);

        bridge.PublishOutbox("_spineDelivAck_OpenMap", MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref seq, 1)), 1);
        Assert.That(bridge.TakeStagedInboxes().Any(s => s.Name == "_spineDelivHead_OpenMap"), Is.False);
    }
}
