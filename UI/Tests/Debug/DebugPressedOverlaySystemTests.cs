using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Tests.Support;
using Xanadu.Tests.Support.Fakes;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Debug;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Layout;
using Xanadu.Ui.Systems.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Tests.Debug;

[TestFixture]
public sealed class DebugPressedOverlaySystemTests : EcsSystemTest
{
    private const float Frame60 = 1f / 60f;

    private ScriptedToggle _toggle = null!;
    private ScriptedPaging _paging = null!;

    protected override void OnEcsSetUp()
    {
        _toggle = new ScriptedToggle { Pressed = true };
        _paging = new ScriptedPaging();
        Root.Add(
            new DebugPressedOverlaySystem(_toggle, Store, Root, paging: _paging, visuals: new FakeVisualRidFactory()));
    }

    private List<string> Texts() => Store.Query<Text>().ToEntityList()
        .Select(entity => entity.GetComponent<Text>().Value).ToList();

    private ArchetypeQuery DebugEntities => Store.Query().WithDisabled().AllTags(Tags.Get<DebugUi>());

    private void AddRectangle() =>
        Store.CreateEntity(new Rectangle(new Rect2(0, 0, 10, 10)));

    [Test]
    public void TheToggleBuildsThePanelsAndRemovesThem()
    {
        Frame();
        Assert.That(Texts(), Does.Contain("F3 ECS DEBUG"));

        _toggle.Pressed = false;
        Frame();
        _toggle.Pressed = true;
        Frame();
        // Closing hides the panels at once and deletes them on the next update.
        Frame();

        Assert.That(Texts(), Does.Not.Contain("F3 ECS DEBUG"));
        Assert.That(DebugEntities.Count, Is.EqualTo(0));
    }

    [Test]
    public void HoldingToggleDoesNotRepeat()
    {
        Frame(3);

        Assert.That(Texts(), Does.Contain("F3 ECS DEBUG"));
    }

    private Entity SystemTree() =>
        Store.Query<UiTree>().ToEntityList().First();

    private Entity Node(string label) =>
        UiTreeControl.Nodes(SystemTree()).First(node => UiTreeControl.Label(node).GetComponent<Text>().Value == label);

    [Test]
    public void GroupsStartClosedAndOneOpenedStaysOpen()
    {
        var group = new SystemGroup("Outer");
        group.Add(new SystemGroup("Inner"));
        Root.Add(group);
        Frame();

        Entity outer = Node("Outer");
        string id = outer.GetComponent<UiTreeNode>().Id;
        Assert.That(UiTreeControl.IsExpanded(SystemTree(), id), Is.False, "a group starts closed");
        Assert.That(UiTreeControl.ParentNode(Node("Inner")), Is.EqualTo(outer), "a system sits under its group");

        UiTreeControl.SetExpanded(SystemTree(), id, true);
        Frame(70);

        Assert.That(UiTreeControl.IsExpanded(SystemTree(), id), Is.True, "refreshing keeps it open");
    }

    [Test]
    public void TheArchetypeTableHasItsColumnsAndRows()
    {
        AddRectangle();
        Frame();

        Assert.That(Texts(), Has.Some.StartsWith("ARCHETYPES "));
        foreach (string column in new[] { "#", "n", "Δ", "cap", "use", "KB", "components", "tags" })
            Assert.That(Texts(), Does.Contain(column));
        Assert.That(Texts(), Does.Contain("Rectangle"));
    }

    /// <summary>The value under a summary tile's label.</summary>
    private string StatValue(string label)
    {
        Entity caption = Store.Query<Text>().ToEntityList().First(entity => entity.GetComponent<Text>().Value == label);
        return caption.Parent.ChildEntities[1].GetComponent<Text>().Value;
    }

    [Test]
    public void ThePanelsLeaveThemselvesOutOfWhatTheyReport()
    {
        AddRectangle();
        Frame(2);

        Assert.That(StatValue("entities"), Is.EqualTo("1"));
        Assert.That(StatValue("containers"), Is.EqualTo("0"));
        Assert.That(Texts(), Has.None.Contains("#DebugUi"));
    }

    [Test]
    public void AColumnGrowsToFitItsWidestCellAndThePanelFollows()
    {
        Frame(3);
        Entity panels = DebugEntities.Entities.First(entity => entity.HasComponent<UiBorder>());
        float before = panels.GetComponent<Rectangle>().Bounds.Size.X;

        // Enough rows that the # column needs more than one digit.
        for (int i = 0; i < 12; i++)
            Store.CreateEntity(new Rectangle(new Rect2(0, 0, 1, 1)), new Position(new Vector2(i, 0)));
        Frame(3);

        Assert.That(panels.GetComponent<Rectangle>().Bounds.Size.X, Is.GreaterThanOrEqualTo(before));
        foreach (Entity cell in Store.Query<Text>().ToEntityList())
        {
            float width = UiNode.Measure(cell.GetComponent<Text>().Value, cell.GetComponent<TextStyle>().FontSize).X;
            Assert.That(cell.GetComponent<Rectangle>().Bounds.Size.X, Is.GreaterThanOrEqualTo(width - 0.01f));
        }
    }

    [Test]
    public void SelectingARowShowsItsFullSignatureAndSample()
    {
        Store.CreateEntity(new Rectangle(new Rect2(0, 0, 10, 10)), new Text("x"));
        Frame();
        Assert.That(Texts(), Has.None.StartsWith("COMPONENTS "), "no row is selected yet");

        _paging.SelectionDown = true;
        Frame();

        Assert.That(string.Join("", Texts().Where(text => text.StartsWith("COMPONENTS "))), Does.Not.Contain("..."));
        Assert.That(Texts(), Has.Some.StartsWith("TAGS "));
        Assert.That(Texts(), Has.Some.StartsWith("ENTITIES "));
    }

    [Test]
    public void ALongSignatureWrapsAcrossLinesRatherThanBeingCut()
    {
        List<string> lines = UiTextFit.Wrap(new string('x', 400), 16, 200);

        Assert.That(lines.Count, Is.GreaterThan(1));
        Assert.That(string.Join("", lines), Has.Length.EqualTo(400));
        Assert.That(lines, Has.All.Matches<string>(line => UiNode.Measure(line, 16).X <= 200));
    }

    [Test]
    public void SelectionDoesNotRepeatWhileTheKeyIsHeld()
    {
        // Creation order puts the single-entity archetype first; the second holds two.
        AddRectangle();
        Store.CreateEntity(new Rectangle(new Rect2(0, 0, 10, 10)), Tags.Get<Dirty>());
        Store.CreateEntity(new Rectangle(new Rect2(0, 0, 10, 10)), Tags.Get<Dirty>());
        Frame();

        _paging.SelectionDown = true;
        Frame(3);

        string entities = Texts().Single(text => text.StartsWith("ENTITIES "));
        Assert.That(
            entities.Split(", ").Length,
            Is.EqualTo(1),
            "the held key selected the first row once and did not advance to the second");
    }

    private static Rect2 World(Entity entity)
    {
        Rect2 local = entity.GetComponent<Rectangle>().Bounds;
        Vector2 at = UiTransform.WorldPosition(entity, entity.GetComponent<Position>().Value);
        return new Rect2(at + local.Position, local.Size).Grow(0.01f);
    }

    /// <summary>A second overlay in place of the first, over a GPU view.</summary>
    private ScriptedGpuWorld OpenOverGpuWorld(string? world)
    {
        _toggle.Pressed = false;
        var view = new ScriptedGpuWorld { World = world };
        Root.Add(new DebugPressedOverlaySystem(
            new ScriptedToggle { Pressed = true }, Store, Root, paging: _paging, visuals: new FakeVisualRidFactory(), gpuWorld: view));
        Root.Add(new UiTabSystem());
        Frame(3);
        return view;
    }

    [Test]
    public void ItOpensOnTheRunningGpuWorldWithTheEcsPanelsOneTabAway()
    {
        ScriptedGpuWorld view = OpenOverGpuWorld("stack learn.widgets");

        Assert.That(Texts(), Does.Contain("F3 GPU ECS DEBUG").And.Contain("stack learn.widgets"));
        Assert.That(Texts(), Does.Not.Contain("F3 ECS DEBUG"));
        Assert.That(view.Showing, Is.True);

        Store.Query<UiTabs>().ToEntityList().First().GetComponent<UiTabs>().Selected = 1;
        Frame(3);

        Assert.That(Texts(), Does.Contain("F3 ECS DEBUG").And.Some.StartsWith("ARCHETYPES "));
        Assert.That(Texts(), Does.Not.Contain("F3 GPU ECS DEBUG"));
        Assert.That(view.Showing, Is.False, "nothing is read back for a hidden tab");
    }

    [Test]
    public void WithNoGpuWorldRunningItSaysSoUntilOneStarts()
    {
        ScriptedGpuWorld view = OpenOverGpuWorld(null);
        Assert.That(Texts(), Has.Some.StartsWith("No GPU world is running"));
        Assert.That(Texts(), Does.Not.Contain("ENTITIES"));

        view.World = "stack learn.widgets";
        Frame(2);

        Assert.That(Texts(), Has.None.StartsWith("No GPU world is running"));
        Assert.That(Texts(), Does.Contain("ENTITIES"));
    }

    private sealed class ScriptedGpuWorld : IGpuWorldView
    {
        public bool Showing { get; set; }

        public int SelectedArchetype { get; set; }

        public GpuWorldSnapshot? Snapshot => null;

        public string? World { get; set; }

        public bool TimingOn => true;

        public IReadOnlyList<GpuTimingRow> Timings => [];

        public void Refresh(float delta)
        {
        }
    }

    private sealed class ScriptedToggle : IOverlayToggleSource
    {
        public bool Pressed;

        public bool IsTogglePressed() => Pressed;
    }

    private sealed class ScriptedPaging : IOverlayPageSource
    {
        public bool Previous;
        public bool Next;
        public bool SelectionUp;
        public bool SelectionDown;
        public bool Sort;

        public bool PreviousPressed() => Previous;

        public bool NextPressed() => Next;

        public bool SelectionUpPressed() => SelectionUp;

        public bool SelectionDownPressed() => SelectionDown;

        public bool SortTogglePressed() => Sort;
    }
}
