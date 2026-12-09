using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Tests.Rendering;

[TestFixture]
public sealed class SpineCanvasBridgeTests
{
    [Test]
    public void SpineResidentTreeFlushesOnlyDirtyRowsAndReadsOutboxes()
    {
        var bridge = new GpuBridgeChannel();
        var trees = new SpineResidentTrees(bridge);
        SpineResidentTree tree = trees.Take();

        int a = tree.Add(new Handle(1));
        int b = tree.Add(new Handle(2));
        tree.SetParent(b, a);
        tree.Column("boxes", Vector4.Zero).Set(a, new Vector4(-100, -50, 100, 50));
        tree.Column("takesInput", 0u).Set(b, 1u);
        tree.Pointer = new Vector2(12, 24);
        trees.Flush(frame: 1);

        Assert.That(bridge.CpuEntities, Is.EqualTo(2));
        IReadOnlyList<StagedInbox> staged = bridge.TakeStagedInboxes();
        Assert.That(staged, Has.Count.GreaterThanOrEqualTo(2));

        // Second flush with no changes sends no uiRows delta
        trees.Flush(frame: 2);
        Assert.That(bridge.TakeStagedInboxes(), Has.All.Matches<StagedInbox>(i => i.Name != "uiRows"));

        // Publish hit & laid box back from GPU outbox
        SpineHitRow[] hitRows = [new SpineHitRow((1u << 16) | (uint)b, 0u, 0u, 2u)];
        bridge.PublishOutbox("hits", MemoryMarshal.AsBytes(hitRows.AsSpan()), hitRows.Length);
        Vector4[] boxes = [new Vector4(-100, -50, 100, 50), new Vector4(-20, -10, 20, 10)];
        bridge.PublishOutbox("laidBoxes", MemoryMarshal.AsBytes(boxes.AsSpan()), boxes.Length);

        Assert.That(tree.Hit.Any, Is.True);
        Assert.That(tree.Hit.Slot, Is.EqualTo(b));
        Assert.That(tree.TryLaid(b, out Vector4 laid, out _), Is.True);
        Assert.That(laid, Is.EqualTo(new Vector4(-20, -10, 20, 10)));
    }

    [Test]
    public void TreesFlushTogetherEachInItsOwnIds()
    {
        var bridge = new GpuBridgeChannel();
        var trees = new SpineResidentTrees(bridge);
        SpineResidentTree first = trees.Take(), second = trees.Take();
        first.Add(new Handle(1));
        second.Add(new Handle(2));
        trees.Flush(frame: 1);

        IReadOnlyList<StagedInbox> staged = bridge.TakeStagedInboxes();
        ReadOnlySpan<SpineUiRowUpdate> rows = MemoryMarshal.Cast<byte, SpineUiRowUpdate>(staged.Single(i => i.Name == "uiRows").Bytes.Span);
        ReadOnlySpan<SpineUiTreeMount> mounts = MemoryMarshal.Cast<byte, SpineUiTreeMount>(staged.Single(i => i.Name == "uiTrees").Bytes.Span);
        Assert.That(rows.Length, Is.EqualTo(2));
        Assert.That(rows[1].EntityId, Is.EqualTo((uint)SpineResidentTrees.TreeIds));
        Assert.That(mounts.Length, Is.EqualTo(2));
        Assert.That(mounts[1].FirstRow, Is.EqualTo((uint)SpineResidentTrees.TreeIds));
        Assert.That(bridge.CpuEntities, Is.EqualTo(SpineResidentTrees.TreeIds + 1));

        trees.Release(first);
        Assert.That(trees.Take(), Is.SameAs(first));
        Assert.Throws<InvalidOperationException>(() => first.AddAt(SpineResidentTrees.TreeIds, new Handle(3)));
    }

    [Test]
    public void MaterialAndGlyphAtlasSyncThroughGpuBridge()
    {
        var bridge = new GpuBridgeChannel();
        var mat = new CanvasMaterial("frosted_glass") { MaterialEntityId = 42u };
        mat.Set("blurLod", 3.5f);
        mat.Set("tint", new Vector4(0.1f, 0.2f, 0.3f, 0.4f));
        mat.SetView("panel", new Handle(7), Transform2D.Identity);
        mat.Lists.Set("customRows", (ReadOnlySpan<uint>)[1u, 2u, 3u]);

        GlyphAtlas.UploadTo(bridge, "glyphPages", 0, [255, 255, 255, 255], 1, 1, layerCount: 4);
        bridge.PublishTextureIndex("glyphPages", 9u);
        Assert.That(bridge.TextureIndex("glyphPages"), Is.EqualTo(9u));

        mat.SyncTo(bridge);
        Assert.That(bridge.TakeStagedScalars(), Has.Count.EqualTo(2));
        Assert.That(bridge.TakeStagedInboxes(), Has.Count.EqualTo(1));

        var views = new List<SpineSurfaceView>();
        mat.CollectSurfaceViews(views, firstSurfaceId: 1u);
        Assert.That(views, Has.Count.EqualTo(1));
        Assert.That(views[0].TargetSurfaceId, Is.EqualTo(1u));
    }
}
