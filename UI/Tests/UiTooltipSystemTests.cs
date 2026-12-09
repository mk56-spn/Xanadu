using System.Linq;
using Xanadu.Tests.Support.Fakes;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiTooltipSystemTests
{
    private EntityStore _store = null!;
    private Entity _target;
    private UiTooltipSystem _system = null!;
    private SystemRoot _root = null!;
    private FakePointer _pointer = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new EntityStore();
        var visuals = new FakeVisualRidFactory();
        UiBuilder ui = UiBuilder.Begin(_store, visuals).Layer(10);
        _target = ui.RectEntity(
            new Vector2(120, 100),
            new Vector2(100, 32),
            Colors.Blue,
            "Target",
            takesInput: true);
        _target.AddComponent(new UiTooltip("A useful hint"));
        _target.AddTag<Hovered>();

        _pointer = new FakePointer { Position = new Vector2(130, 110) };
        _system = new UiTooltipSystem(
            _store,
            _pointer,
            visuals,
            new Vector2(800, 600));
        _root = new SystemRoot(_store);
        _root.Add(_system);
    }

    [Test]
    public void TheTooltipWaitsThenFollowsTheHoveredControl()
    {
        Frame(0.1f);
        Assert.That(TooltipText(), Is.Empty);

        Frame(0.4f);
        Assert.That(TooltipText(), Is.EqualTo("A useful hint"));
        Assert.That(UiLayout.IsHidden(_system.Tooltip), Is.False);
    }

    [Test]
    public void PressingThePointerHidesTheTooltip()
    {
        Frame(0.5f);
        Assert.That(TooltipText(), Is.Not.Empty);

        _pointer.Pressed = true;
        Frame(0.1f);

        Assert.That(TooltipText(), Is.Empty);
        Assert.That(UiLayout.IsHidden(_system.Tooltip), Is.True);
    }

    [Test]
    public void ATooltipNearTheEdgeStaysOnScreen()
    {
        _pointer.Position = new Vector2(795, 595);
        Frame(0.5f);

        Rect2 area = new(
            _system.Tooltip.GetComponent<Position>().Value -
            _system.Tooltip.GetComponent<Rectangle>().Bounds.Size / 2,
            _system.Tooltip.GetComponent<Rectangle>().Bounds.Size);

        Assert.That(area.Position.X, Is.GreaterThanOrEqualTo(0f));
        Assert.That(area.Position.Y, Is.GreaterThanOrEqualTo(0f));
        Assert.That(area.End.X, Is.LessThanOrEqualTo(800f));
        Assert.That(area.End.Y, Is.LessThanOrEqualTo(600f));
    }

    [Test]
    public void ALongTooltipWrapsAndGrowsTall()
    {
        _target.GetComponent<UiTooltip>().Text = string.Join(" ", Enumerable.Repeat("a paragraph of hover text", 12));
        Frame(0.5f);

        Entity label = UiTooltipPanel.Label(_system.Tooltip);
        Assert.That(label.Tags.Has<TextWrap>(), Is.True);
        Assert.That(_system.Tooltip.GetComponent<Rectangle>().Bounds.Size.Y, Is.GreaterThan(26f * 2));
        Assert.That(label.GetComponent<Rectangle>().Bounds.Size.X, Is.LessThan(_system.Tooltip.GetComponent<Rectangle>().Bounds.Size.X));
    }

    [Test]
    public void APictureGoesOverTheTextAtItsLooksProportions()
    {
        Entity look = UiBuilder.Begin(_store, new FakeVisualRidFactory()).Layer(10).ImageEntity(Vector2.Zero, new Vector2(320, 180), new Handle(7));
        _target.AddComponent(new Subject(look));
        _target.AddTag<TooltipPicture>();
        Frame(0.5f);

        Entity picture = _system.Tooltip.ChildEntities.First(child => child.HasComponent<UiImage>());
        Assert.That(UiLayout.IsHidden(picture), Is.False);
        Assert.That(picture.GetComponent<UiImage>().Texture, Is.EqualTo(new Handle(7)));
        Vector2 size = picture.GetComponent<Rectangle>().Bounds.Size;
        Assert.That(size.X / size.Y, Is.EqualTo(16f / 9f).Within(0.01f));
        Assert.That(picture.GetComponent<Position>().Value.Y, Is.LessThan(UiTooltipPanel.Label(_system.Tooltip).GetComponent<Position>().Value.Y));
        Assert.That(_system.Tooltip.GetComponent<Rectangle>().Bounds.Size.Y, Is.GreaterThan(size.Y + 26f));

        _target.RemoveTag<TooltipPicture>();
        Frame(0.1f);
        Assert.That(UiLayout.IsHidden(picture), Is.True);
    }

    private string TooltipText() =>
        UiTooltipPanel.Label(_system.Tooltip).GetComponent<Text>().Value;

    private void Frame(float delta) =>
        _root.Update(new UpdateTick(delta, 0));

    private sealed class FakePointer : IPointerInputSource
    {
        public Vector2 Position;
        public bool Pressed;

        public PointerInput Read() => new(Position, Pressed);
    }
}
