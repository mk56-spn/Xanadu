using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;
using Position = Xanadu.Core.Position;
using Rect2 = Xanadu.Core.Maths.Rect2;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class ScrollSystemTests
{

    [Test]
    public void WithNoViewportUnderThePointerTheWheelIsLeftForTheHost()
    {
        var store = new EntityStore();
        Entity viewport = Viewport(store, 1);
        var pointer = new Pointer { Notches = -1, Position = new Vector2(1500, 900) };
        var root = new SystemRoot(store);
        root.Add(new ScrollSystem(pointer, pointer));

        root.Update(new UpdateTick(1f / 60f, 0));

        Assert.That(pointer.Notches, Is.EqualTo(-1));
        Assert.That(viewport.GetComponent<ScrollOffset>().Value, Is.Zero);
    }

    [Test]
    public void APooledListMovesToAnyRowAndStopsAtItsEnds()
    {
        var store = new EntityStore();
        Entity list = store.CreateEntity(new Laid { Box = new Rect2(0, 0, 200, 98) }, new UiList { RowHeight = 18, Gap = 2 });
        for (int i = 0; i < 8; i++)
            list.AddChild(store.CreateEntity());
        UiLists.SetCount(list, 1000);
        Assert.That(list.GetComponent<UiList>().Fits, Is.EqualTo(5), "as many rows as its height holds");

        UiLists.MoveTo(list, 500);
        Assert.That(list.GetComponent<UiList>().First, Is.EqualTo(500));
        UiLists.MoveTo(list, 2000);
        Assert.That(list.GetComponent<UiList>().First, Is.EqualTo(995), "the last page, full");
        UiLists.MoveTo(list, -3);
        Assert.That(list.GetComponent<UiList>().First, Is.Zero);
    }

    [Test]
    public void AnEditorWithNoViewportAnywhereStillScrolls()
    {
        var store = new EntityStore();
        Entity editor = TextEditors.Create(store, default, new Rect2(400, 200, 300, 200), "a\nb\nc\nd\ne\nf\ng\nh");
        var pointer = new Pointer { Notches = -1 };
        var root = new SystemRoot(store);
        root.Add(new ScrollSystem(pointer, pointer));

        root.Update(new UpdateTick(1f / 60f, 0));

        Assert.That(pointer.Notches, Is.Zero);
        Assert.That(editor.GetComponent<TextEditor>().Layout.Scroll, Is.EqualTo(3));
    }

    [Test]
    public void ShiftAndTheWheelScrollAnEditorSideways()
    {
        var store = new EntityStore();
        Entity editor = TextEditors.Create(store, default, new Rect2(400, 200, 300, 200), new string('x', 200) + "\nb");
        var pointer = new Pointer { Notches = -2, Shift = true };
        var root = new SystemRoot(store);
        root.Add(new ScrollSystem(pointer, pointer));

        root.Update(new UpdateTick(1f / 60f, 0));
        TextEditorLayout layout = editor.GetComponent<TextEditor>().Layout;
        Assert.That((layout.Scroll, layout.FirstColumn), Is.EqualTo((0, 16)));

        pointer.Notches = 5;
        root.Update(new UpdateTick(1f / 60f, 0));
        Assert.That(layout.FirstColumn, Is.Zero, "never scrolls left of the first column");
    }

    [Test]
    public void ControlAndTheWheelZoomAnEditorsCode()
    {
        var store = new EntityStore();
        Entity editor = TextEditors.Create(store, default, new Rect2(400, 200, 300, 200), "a\nb");
        var pointer = new Pointer { Notches = 1, Control = true };
        var root = new SystemRoot(store);
        root.Add(new ScrollSystem(pointer, pointer));

        root.Update(new UpdateTick(1f / 60f, 0));

        Assert.That(editor.GetComponent<TextSize>().Value, Is.EqualTo(TextEditorView.Zoom(TextEditorView.DefaultSize, 1)));
        Assert.That(editor.GetComponent<TextEditor>().Layout.FontSize, Is.EqualTo(editor.GetComponent<TextSize>().Value));
    }

    [TestCase(40, 0, TestName = "ALongEditorInAPageTakesTheWheelItself")]
    [TestCase(3, 48, TestName = "AnEditorWhoseTextFitsLeavesTheWheelToItsPage")]
    public void AnEditorInsideAScrollingPage(int lines, int pageScrolls)
    {
        var store = new EntityStore();
        Entity page = store.CreateEntity(new ScrollOffset(), new Laid(),
            new PointerIn { Shows = true, Fraction = new Vector2(0.5f, 0.5f) });
        Entity editor = TextEditors.Create(store, default, new Rect2(400, 200, 300, 200), string.Join('\n', new string[lines]));
        page.AddChild(editor);
        var pointer = new Pointer { Notches = -1 };
        var root = new SystemRoot(store);
        root.Add(new ScrollSystem(pointer, pointer));

        root.Update(new UpdateTick(1f / 60f, 0));

        Assert.That(page.GetComponent<ScrollOffset>().Value, Is.EqualTo(pageScrolls));
        Assert.That(editor.GetComponent<TextEditor>().Layout.Scroll, Is.EqualTo(pageScrolls == 0 ? 3 : 0));
    }

    [Test]
    public void AnOpenDropdownListOverAPageSwallowsTheWheel()
    {
        var store = new EntityStore();
        Entity page = store.CreateEntity(new ScrollOffset(), new Laid(),
            new PointerIn { Shows = true, Fraction = new Vector2(0.5f, 0.5f) });
        Entity list = store.CreateEntity(Tags.Get<Xanadu.Core.TakesInput, DropdownListPanel>());
        page.AddChild(list);
        var pointer = new Pointer { Notches = -1 };
        GpuAnswer.Over(store, pointer.Position, list);
        var root = new SystemRoot(store);
        root.Add(new ScrollSystem(pointer, pointer));

        root.Update(new UpdateTick(1f / 60f, 0));

        Assert.That(pointer.Notches, Is.Zero);
        Assert.That(page.GetComponent<ScrollOffset>().Value, Is.Zero);
    }

    private sealed class Pointer : IPointerInputSource, IWheelSource
    {
        public Vector2 Position = new(500, 300);

        public int Notches { get; set; }

        public bool Control { get; set; }

        public bool Shift { get; set; }

        public PointerInput Read() => new(Position, false);

        public int TakeWheel()
        {
            int notches = Notches;
            Notches = 0;
            return notches;
        }
    }

    private static Entity Viewport(EntityStore store, int layerZ)
    {
        Entity layer = store.CreateEntity(new Layer(layerZ));
        Entity content = store.CreateEntity(
            new Position(Vector2.Zero),
            new Rectangle(new Rect2(-100, -500, 200, 1000)));
        Entity viewport = store.CreateEntity(
            new Position(new Vector2(500, 300)),
            new Rectangle(new Rect2(-100, -100, 200, 200)),
            new ScrollOffset());
        viewport.AddChild(content);
        layer.AddChild(viewport);
        return viewport;
    }
}
