using Xanadu.Tests.Support.Fakes;
using System.Linq;
using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Layout;
using Xanadu.Ui.Systems.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiTreeOverlaySystemTests : EcsSystemTest
{
    private ScriptedToggle _toggle = null!;
    private ScriptedPointer _pointer = null!;
    private UiTreeOverlaySystem _tree = null!;

    protected override void OnEcsSetUp()
    {
        _toggle = new ScriptedToggle();
        _pointer = new ScriptedPointer();
        Root.Add(new UiTreeSystem());
        Root.Add(new ScrollSystem(_pointer));

        // The panel deletes its rows on close, so like in the game it plays back separately from layout.
        var debug = new Friflo.Engine.ECS.Systems.SystemGroup("Debug");
        debug.Add(_tree = new UiTreeOverlaySystem(_toggle, new FakeVisualRidFactory(), _pointer));
        Root.Add(debug);
    }

    private Entity Panel(Entity? parent = null, Vector2? position = null)
    {
        Entity panel = Store.CreateEntity(
            new Position(position ?? new Vector2(200, 200)),
            new Rectangle(new Rect2(-100, -100, 200, 200)),
            new Drawable(0),
            new UiContainer(StackDirection.Vertical));
        parent?.AddChild(panel);
        return panel;
    }

    private Entity Button(string label, Entity parent)
    {
        Entity button = Store.CreateEntity(
            new Position(Vector2.Zero),
            new Rectangle(new Rect2(-25, -10, 50, 20)),
            new Drawable(0),
            new Text(label),
            Tags.Get<ButtonVisual>());
        parent.AddChild(button);
        return button;
    }

    private void Open()
    {
        _toggle.Pressed = true;
        Frame();
        _toggle.Pressed = false;
        Frame(2);
    }

    private void Press(Entity entity)
    {
        entity.AddTag<Pressed>();
        Frame();
        entity.RemoveTag<Pressed>();
        Frame();
    }

    private Entity Command(UiTreeCommand id, int arg = 0) =>
        Store.Query<UiCommand>().Entities.First(e => e.GetComponent<UiCommand>().Is(id) && e.GetComponent<UiCommand>().Arg == arg);

    private Entity Tree() => Store.Query<UiTree>().ToEntityList().First();

    /// <summary>The tree's row names on screen, top to bottom.</summary>
    private string[] Rows() =>
        UiTreeControl.Nodes(Tree())
            .Where(n => !UiLayout.IsHidden(n))
            .Select(n => UiTreeControl.Label(n).GetComponent<Text>().Value)
            .Where(text => text.Length > 0)
            .ToArray();

    private Entity NameRow(string startsWith) =>
        UiTreeControl.Nodes(Tree())
            .Select(UiTreeControl.Label)
            .First(l => l.GetComponent<Text>().Value.StartsWith(startsWith));

    private string[] Props() =>
        Store.Query<Text>().Entities.Select(e => e.GetComponent<Text>().Value).ToArray();

    [Test]
    public void TheCatcherKeepsThePickedButtonFromBeingPressed()
    {
        Panel();
        Open();

        Entity catcher = Command(UiTreeCommand.PickHere);
        Assert.That(UiLayout.IsHidden(catcher), Is.False);
        Assert.That(catcher.Tags.Has<TakesInput>(), Is.True);
    }

    [Test]
    public void ClosingRemovesThePanelAndItsMarks()
    {
        Entity outer = Panel();
        Entity play = Button("PLAY", outer);
        _pointer.Current = new PointerInput(new Vector2(200, 200), false);
        Open();
        Press(Command(UiTreeCommand.PickHere));

        Open();

        Assert.That(Store.Query<UiList>().Count, Is.EqualTo(0));
        Assert.That(play.Tags.Has<UiTreeOverlaySelected>(), Is.False);
        Assert.That(play.Tags.Has<UiTreeOverlayHovered>(), Is.False);
        Assert.That(Store.Query<UiCommand>().Count, Is.EqualTo(0));
    }

    [Test]
    public void OpeningOverLargeTreeStaysLazyAndExpandsOnDemand()
    {
        Entity root = Panel();
        for (int i = 0; i < 60; i++)
        {
            Entity branch = Panel(root);
            for (int j = 0; j < 50; j++)
                Button($"Item {i}-{j}", branch);
        }

        Open();

        // 3,061 scene entities, but opening F4 only materialises the root + 1 collapsed stub.
        Assert.That(UiTreeControl.Nodes(Tree()).Count(), Is.LessThan(10));

        // Unfolding the root lazily loads its 60 branches (each collapsed with its own stub).
        Entity rootNode = UiTreeControl.FindNode(Tree(), root.Id.ToString());
        UiTreeControl.SetExpanded(rootNode, true);
        Frame(2);
        Assert.That(UiTreeControl.Nodes(Tree()).Count(), Is.GreaterThan(60));
        Assert.That(UiTreeControl.Nodes(Tree()).Count(), Is.LessThan(200));
    }

    private sealed class ScriptedPointer : IPointerInputSource
    {
        public PointerInput Current = new(new Vector2(-1000, -1000), false);
        public PointerInput Read() => Current;
    }

    private sealed class ScriptedToggle : IOverlayToggleSource
    {
        public bool Pressed;
        public bool IsTogglePressed() => Pressed;
    }
}
