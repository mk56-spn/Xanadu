using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Tests.Input;

/// <summary>
/// What the input system does with the GPU's answer (<see cref="GpuAnswer"/> stands for it): hover, presses that wait
/// for the answer about where they went down, releases. Which entity is on top is the GPU's hit test, not tested here.
/// </summary>
[TestFixture]
public sealed class InputSystemTests : EcsSystemTest
{
    private static readonly Vector2 Here = new(100, 100), There = new(300, 100);

    private ScriptedPointerInput _input = null!;

    protected override void OnEcsSetUp()
    {
        _input = new ScriptedPointerInput();
        Root.Add(new InputSystem(_input));
    }

    [Test]
    public void HoverTagTracksTheButtonUnderThePointer()
    {
        Entity button = AddInput(button: true);
        Entity plain = AddInput();

        Point(Here, false, button);
        Assert.That(button.Tags.Has<Hovered>(), Is.True);

        Point(There, false, plain);
        Assert.That(button.Tags.Has<Hovered>(), Is.False);
        Assert.That(plain.Tags.Has<Hovered>(), Is.False);
    }

    [Test]
    public void APressWaitsForTheAnswerAboutWhereItWentDown()
    {
        Entity before = AddInput(), under = AddInput();
        GpuAnswer.Over(Store, There, before);

        // The pointer jumped and pressed in one frame: the GPU still speaks of where it was.
        _input.Current = new PointerInput(Here, true);
        Frame();
        Assert.That(before.Tags.Has<Pressed>(), Is.False);
        Assert.That(under.Tags.Has<Pressed>(), Is.False);

        GpuAnswer.Over(Store, Here, under);
        Frame();
        Assert.That(under.Tags.Has<Pressed>(), Is.True);
        Assert.That(before.Tags.Has<Pressed>(), Is.False);
    }

    [Test]
    public void ReleaseClearsPressed()
    {
        Entity input = AddInput();

        Point(Here, true, input);
        Assert.That(input.Tags.Has<Pressed>(), Is.True);

        Point(Here, false, input);
        Assert.That(input.Tags.Has<Pressed>(), Is.False);
    }

    [Test]
    public void AQuickClickPressesForAFrameThenLetsGo()
    {
        Entity input = AddInput();

        _input.Current = new PointerInput(Here, true);
        Frame();
        _input.Current = new PointerInput(Here, false);
        GpuAnswer.Over(Store, Here, input);
        Frame();
        Assert.That(input.Tags.Has<Pressed>(), Is.True);

        Frame();
        Assert.That(input.Tags.Has<Pressed>(), Is.False);
    }

    [Test]
    public void PressOverNothingPressesNothing()
    {
        Entity input = AddInput();

        Point(Here, true, default);

        Assert.That(input.Tags.Has<Pressed>(), Is.False);
    }

    [Test]
    public void AGreyedOutTargetIsNotPressed()
    {
        Entity input = AddInput();
        input.AddTag<UiDisabled>();

        Point(Here, true, input);

        Assert.That(input.Tags.Has<Pressed>(), Is.False);
    }

    [Test]
    public void ThePressIsMarkedOnThePointerWhereItWentDown()
    {
        Entity input = AddInput();

        Point(Here, true, input);
        Assert.That(UiPointerEntity.Find(Store).GetComponent<PointerDown>().At, Is.EqualTo(Here));

        Point(Here, false, input);
        Assert.That(UiPointerEntity.Find(Store).HasComponent<PointerDown>(), Is.False);
    }

    private Entity AddInput(bool button = false)
    {
        Entity entity = Store.CreateEntity(Tags.Get<TakesInput>());
        if (button)
            entity.AddTag<ButtonVisual>();
        return entity;
    }

    /// <summary>The pointer at <paramref name="at"/>, the GPU having said what is under it, for one frame.</summary>
    private void Point(Vector2 at, bool pressed, Entity over)
    {
        _input.Current = new PointerInput(at, pressed);
        GpuAnswer.Over(Store, at, over);
        Frame();
    }

    private sealed class ScriptedPointerInput : IPointerInputSource
    {
        public PointerInput Current;

        public PointerInput Read() => Current;
    }
}
