using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiToggleTests
{
    [Test]
    public void APressFlipsTheToggleAndItsOwnerReceivesTheNativeEvent()
    {
        var store = new EntityStore();
        Entity toggle = store.CreateEntity(new Toggle("ON", "OFF", false), new Text("OFF"));
        var events = new System.Collections.Generic.List<bool>();
        toggle.OnToggled(events.Add);

        var root = new SystemRoot(store);
        root.Add(new ToggleSystem());

        toggle.AddTag<Pressed>();
        root.Update(new UpdateTick(1f / 60f, 0));
        root.Update(new UpdateTick(1f / 60f, 1));
        toggle.RemoveTag<Pressed>();
        root.Update(new UpdateTick(1f / 60f, 2));
        toggle.AddTag<Pressed>();
        root.Update(new UpdateTick(1f / 60f, 3));

        Assert.That(events, Is.EqualTo(new[] { true, false }));
        Assert.That(toggle.GetComponent<Toggle>().Value, Is.False);
    }

    [Test]
    public void HoldingDoesNotFlipRepeatedly()
    {
        var store = new EntityStore();
        Entity toggle = store.CreateEntity(new Toggle("ON", "OFF", false), new Text("OFF"), Tags.Get<Pressed>());

        var root = new SystemRoot(store);
        root.Add(new ToggleSystem());

        root.Update(new UpdateTick(1f / 60f, 0));
        root.Update(new UpdateTick(1f / 60f, 1));
        root.Update(new UpdateTick(1f / 60f, 2));

        Assert.That(toggle.GetComponent<Toggle>().Value, Is.True);
    }
}
