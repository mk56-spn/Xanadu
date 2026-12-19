using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Tests.Support.Fakes;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Ui.Tests;

/// <summary>Splits: a press on the bar drags its sibling's size, held inside its least and the room the growing sibling keeps; folds and comes back; a double press puts the default back.</summary>
[TestFixture]
public sealed class UiSplitSystemTests
{
    private EntityStore _store = null!;
    private SystemRoot _root = null!;
    private readonly FakePointerInput _pointer = new();
    private Entity _left, _bar, _centre;
    private readonly List<SplitMoved> _events = [];

    [SetUp]
    public void SetUp()
    {
        _store = new EntityStore();
        UiNode row = UiNode.Layer(_store, default, 0, new FakeVisualRidFactory()).Row();
        _left = row.Column().Width(200).Entity;
        _bar = row.Split(min: 100, rest: 300, @default: 250, folds: true).Entity;
        _centre = row.Column().Grow().Entity;
        _store.GetCommandBuffer().Playback();
        Lay(_left, 0, 200);
        Lay(_bar, 200, UiNode.SplitThickness);
        Lay(_centre, 206, 800);
        _bar.AddComponent(new PointerIn { Shows = true, Fraction = new Vector2(0.5f, 0.5f) });
        _events.Clear();
        _bar.AddSignalHandler<SplitMoved>(signal => _events.Add(signal.Event));
        _root = new SystemRoot(_store);
        _root.Add(new UiSplitSystem(_pointer));
    }

    private static void Lay(Entity entity, float x, float width) => entity.AddComponent(new Laid(new Rect2(x, 0, width, 600), Vector2.Zero));

    private void Frame(float x, bool pressed, Entity? over = null)
    {
        // The bar is under the pointer only where the test says.
        ref PointerIn pointing = ref _bar.GetComponent<PointerIn>();
        pointing.Shows = over is null || over == _bar;
        _pointer.Current = new PointerInput(new Vector2(x, 100), pressed);
        _root.Update(new UpdateTick(1f / 60f, 0));
    }

    private float LeftWidth => _left.GetComponent<Rectangle>().Bounds.Size.X;

    [Test]
    public void ADragSizesTheSiblingBefore()
    {
        Frame(203, true);
        Frame(283, true, _centre);
        Frame(283, false, _centre);
        Assert.That(LeftWidth, Is.EqualTo(280));
        Assert.That(_events, Is.EqualTo(new[] { new SplitMoved(200, false) }), "the box reads as laid until the GPU lays it again");
    }

    [Test]
    public void TheGrowingSiblingKeepsItsRest()
    {
        Frame(203, true);
        Frame(1500, true, _centre);
        Assert.That(LeftWidth, Is.EqualTo(200 + 800 - 300));
    }

    [Test]
    public void PulledUnderHalfItsLeastItFoldsAndComesBack()
    {
        Frame(203, true);
        Frame(63, true, _centre);
        Assert.That(LeftWidth, Is.EqualTo(100), "held at its least above half of it");
        Frame(10, true, _centre);
        Assert.That(UiLayout.IsHidden(_left), Is.True);
        Frame(163, true, _centre);
        Assert.That(UiLayout.IsHidden(_left), Is.False);
        Assert.That(LeftWidth, Is.EqualTo(160));
    }

    [Test]
    public void ADoublePressPutsTheDefaultBack()
    {
        Frame(203, true);
        Frame(203, false);
        Frame(203, true);
        Assert.That(LeftWidth, Is.EqualTo(250));
        Assert.That(_events, Is.EqualTo(new[] { new SplitMoved(200, false), new SplitMoved(250, false) }));
    }

    [Test]
    public void APressElsewhereTakesNothing()
    {
        Frame(600, true, _centre);
        Frame(203, true);
        Frame(400, true, _centre);
        Assert.That(LeftWidth, Is.EqualTo(200));
    }
}
