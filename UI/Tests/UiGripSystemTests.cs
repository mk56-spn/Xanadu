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

/// <summary>Grips: the least reach in range is taken, the held one hears every move wherever the pointer goes, and lets go once.</summary>
[TestFixture]
public sealed class UiGripSystemTests
{
    private EntityStore _store = null!;
    private SystemRoot _root = null!;
    private readonly FakePointerInput _pointer = new();
    private Entity _body, _dot;
    private readonly List<string> _events = [];

    [SetUp]
    public void SetUp()
    {
        _store = new EntityStore();
        UiNode layer = UiNode.Layer(_store, default, 0, new FakeVisualRidFactory());
        _body = layer.Grip(40).At(new Vector2(100, 100)).Entity;
        _dot = layer.Grip(10, Tags.Get<GripDot>()).At(new Vector2(120, 100)).Entity;
        _events.Clear();
        foreach ((Entity grip, string name) in new[] { (_body, "body"), (_dot, "dot") })
        {
            grip.AddSignalHandler<GripTaken>(signal => _events.Add($"{name} taken {signal.Event.Pointer.X}"));
            grip.AddSignalHandler<GripPulled>(signal => _events.Add($"{name} pulled {signal.Event.Pointer.X}"));
            grip.AddSignalHandler<GripLetGo>(_ => _events.Add($"{name} let go"));
        }

        _root = new SystemRoot(_store);
        _root.Add(new UiGripSystem(_pointer));
    }

    private void Frame(float x, bool pressed)
    {
        _pointer.Current = new PointerInput(new Vector2(x, 100), pressed);
        _root.Update(new UpdateTick(1f / 60f, 0));
    }

    [Test]
    public void APressThatStartedElsewhereTakesNothing()
    {
        Frame(500, true);
        Frame(100, true);
        Frame(100, false);
        Assert.That(_events, Is.Empty);
    }

    [Test]
    public void AHiddenGripIsNotTaken()
    {
        UiLayout.SetHidden(_dot, true);
        UiLayout.SetHidden(_body, true);
        _store.GetCommandBuffer().Playback();
        Frame(118, true);
        Assert.That(_events, Is.Empty);
    }
}
