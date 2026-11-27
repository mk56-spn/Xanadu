using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiDisabledTests
{
    [Test]
    public void DisablingClearsInteractionStateAndEnablingRestoresTheControl()
    {
        var store = new EntityStore();
        Entity button = store.CreateEntity(
            new FillColor(Colors.Blue),
            Tags.Get<ButtonVisual, Pressed, Hovered, Focused, TextFieldFocused>());

        UiLayout.SetDisabled(button, true);

        Entity disabled = store.GetEntityById(button.Id);
        Assert.That(disabled.Tags.Has<UiDisabled>(), Is.True);
        Assert.That(disabled.Tags.Has<Pressed>(), Is.False);
        Assert.That(disabled.Tags.Has<Hovered>(), Is.False);
        Assert.That(disabled.Tags.Has<Focused>(), Is.False);
        Assert.That(disabled.Tags.Has<TextFieldFocused>(), Is.False);

        UiLayout.SetDisabled(disabled, false);
        Entity enabled = store.GetEntityById(button.Id);
        Assert.That(enabled.Tags.Has<UiDisabled>(), Is.False);
    }
}
