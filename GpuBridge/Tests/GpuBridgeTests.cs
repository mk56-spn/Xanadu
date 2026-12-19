using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.GpuBridge;

namespace Xanadu.GpuBridge.Tests;

[TestFixture]
public sealed class GpuBridgeTests
{
    private readonly record struct PointerRow(float X, float Y, uint Buttons);
    private readonly record struct ClickRow(uint EntityId, uint Kind);

    [Test]
    public void InboxRoundTripsThroughBackendStaging()
    {
        var bridge = new GpuBridgeChannel();
        var pointerId = new InboxId<PointerRow>("pointer");

        Span<PointerRow> span = bridge.WriteInbox(pointerId, 2);
        span[0] = new PointerRow(10f, 20f, 1u);
        span[1] = new PointerRow(30f, 40f, 2u);

        IReadOnlyList<StagedInbox> staged = bridge.TakeStagedInboxes();
        Assert.That(staged, Has.Count.EqualTo(1));
        Assert.That(staged[0].Name, Is.EqualTo("pointer"));
        Assert.That(staged[0].Count, Is.EqualTo(2));

        ReadOnlySpan<PointerRow> rows = MemoryMarshal.Cast<byte, PointerRow>(staged[0].Bytes.Span);
        Assert.That(rows[0], Is.EqualTo(new PointerRow(10f, 20f, 1u)));
        Assert.That(rows[1], Is.EqualTo(new PointerRow(30f, 40f, 2u)));

        // Second take with no new writes returns empty
        Assert.That(bridge.TakeStagedInboxes(), Is.Empty);
    }

    [Test]
    public void OutboxPublishesAndReadsTypedRows()
    {
        var bridge = new GpuBridgeChannel();
        var clickId = new OutboxId<ClickRow>("clicks");

        Assert.That(bridge.ReadOutbox(clickId).Length, Is.EqualTo(0));

        ClickRow[] gpuData = [new ClickRow(42u, 1u), new ClickRow(99u, 3u)];
        bridge.PublishOutbox("clicks", MemoryMarshal.AsBytes(gpuData.AsSpan()), gpuData.Length);

        ReadOnlySpan<ClickRow> read = bridge.ReadOutbox(clickId);
        Assert.That(read.Length, Is.EqualTo(2));
        Assert.That(read[0], Is.EqualTo(new ClickRow(42u, 1u)));
        Assert.That(read[1], Is.EqualTo(new ClickRow(99u, 3u)));
    }

    [Test]
    public void ScalarsTexturesAndSamplesValidateAndStage()
    {
        var bridge = new GpuBridgeChannel();
        bridge.SetScalar("time", 1.5f);
        bridge.SetTexture("glyphs", 0, [255, 0, 128, 255], 1, 1, layerCount: 4);

        IReadOnlyList<StagedScalar> scalars = bridge.TakeStagedScalars();
        Assert.That(scalars, Has.Count.EqualTo(1));
        Assert.That(MemoryMarshal.Read<float>(scalars[0].Bytes.Span), Is.EqualTo(1.5f));

        IReadOnlyList<StagedTexture> textures = bridge.TakeStagedTextures();
        Assert.That(textures, Has.Count.EqualTo(1));
        Assert.That(textures[0].Width, Is.EqualTo(1));
        Assert.That(textures[0].Height, Is.EqualTo(1));
        Assert.That(textures[0].LayerCount, Is.EqualTo(4));

        Assert.That(bridge.TextureIndex("glyphs"), Is.EqualTo(0u));
        bridge.PublishTextureIndex("glyphs", 7u);
        Assert.That(bridge.TextureIndex("glyphs"), Is.EqualTo(7u));

        bridge.FinalFrameSamples = 4;
        Assert.That(bridge.FinalFrameSamples, Is.EqualTo(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => bridge.FinalFrameSamples = 2);
    }

    [Test]
    public void BufferFillsAndResultsAreTakenOnce()
    {
        var bridge = new GpuBridgeChannel();
        bridge.SetBuffer("points", [1, 2, 3, 4]);
        bridge.RequestBuffer("points");
        bridge.RequestBuffer("points");

        IReadOnlyList<StagedBuffer> fills = bridge.TakeStagedBuffers();
        Assert.That(fills, Has.Count.EqualTo(1));
        Assert.That(fills[0].Bytes.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
        Assert.That(bridge.TakeStagedBuffers(), Is.Empty);
        Assert.That(bridge.TakeRequestedBuffers(), Is.EqualTo(new[] { "points" }));
        Assert.That(bridge.TakeRequestedBuffers(), Is.Empty);

        Assert.That(bridge.TakeBuffer("points"), Is.Null);
        bridge.PublishBuffer("points", [9, 8]);
        Assert.That(bridge.TakeBuffer("points"), Is.EqualTo(new byte[] { 9, 8 }));
        Assert.That(bridge.TakeBuffer("points"), Is.Null);
    }

    [Test]
    public void SurfaceImagesRequestedAreHandedOverOnce()
    {
        var bridge = new GpuBridgeChannel();
        bridge.RequestSurface("glow", 1);
        bridge.RequestSurface("glow", 1);
        Assert.That(bridge.TakeRequestedSurfaces(), Is.EqualTo(new[] { ("glow", 1) }));
        Assert.That(bridge.TakeRequestedSurfaces(), Is.Empty);

        Assert.That(bridge.TakeSurface("glow"), Is.Null);
        var image = new SurfaceImage("glow", 1, 1, 1, 1, 1, SurfaceTexels.Rgba8, [1, 2, 3, 4]);
        bridge.PublishSurface(image);
        Assert.That(bridge.TakeSurface("glow"), Is.SameAs(image));
        Assert.That(bridge.TakeSurface("glow"), Is.Null);
    }
}
