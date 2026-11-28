using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Ui.Systems.Timeline;

namespace Xanadu.Tests.VisualTests;

/// <summary>
/// The editor's ruler answered by the timeline's GPU stack (Assets/Shaders/Engine/timeline): a press on empty ruler
/// scrubs the playhead to the time under it, a press on a note picks it, and dragging it later retimes it.
/// </summary>
public sealed class EditorTimelineSceneTest : SceneTest
{
    public override string Name => "Editor timeline on the GPU";
    public override string Slug => "editor-timeline";

    private Entity _note;

    protected override void SetUpSteps()
    {
        AddStep("open editor", () => Context.Scenes.Start(SceneKind.Editor));
        AddUntilStep("wait for editor", () => Context.Scenes.Current == SceneKind.Editor && !Editor().IsNull);
        AddStep("load the test track", () =>
        {
            foreach (Entity level in Context.Entities.Query<LevelInfo>().Entities)
                level.GetComponent<LevelInfo>().Song = TestContent.Song("waveform", "Waveform");
        });
        AddUntilStep("wait for the song", () => Editor().GetComponent<Playhead>().DurationMs > 0);
        AddStep("place notes", () =>
        {
            foreach (long time in new long[] { 1_000, 3_000, 4_000 })
                Context.Entities.CreateEntity(new Note(time, new Vector2(300, 300)));
            _note = Context.Entities.CreateEntity(new Note(2_000, new Vector2(300, 300)));
        });
        AddUntilStep("the GPU answers for the ruler", () => Stack()?.Answer is not null && Item(_note) is not null);

        AddStep("press empty ruler at 1.5 s", () => Context.Pointer.Click(OnRuler(1_500)));
        AddWaitStep("hold", 2);
        AddStep("let go", () => Context.Pointer.Release());
        AddUntilStep("the playhead is at 1.5 s", () => Math.Abs(Editor().GetComponent<Playhead>().TimeMs - 1_500) < 25);

        AddStep("press the 2 s note", () => Context.Pointer.Click(Item(_note)!.Value.Area.GetCenter()));
        AddUntilStep("it is picked", () => Editor().GetComponent<NoteSelection>().Contains(_note));
        AddStep("drag it later", () => Context.Pointer.Position = Context.Pointer.Position with { X = OnRuler(2_600).X });
        AddUntilStep("it moved later", () => _note.GetComponent<Note>().TimeMs > 2_200);
        AddStep("let go", () => Context.Pointer.Release());
    }

    private Entity Editor()
    {
        Entity found = default;
        foreach (Entity entity in Context.Entities.Query<Playhead, TimelineFrame>().Entities)
            found = entity;
        return found;
    }

    private TimelineStack? Stack() => Editor().TryGetComponent(out TimelineLayer layer) ? layer.Stack : null;

    private TimelineScene Scene() => Editor().GetComponent<TimelineFrame>().Scene!;

    /// <summary>The point on the ruler's middle at a time.</summary>
    private Vector2 OnRuler(double ms) => new(Scene().Axis.X(ms), Scene().ScrubBand.GetCenter().Y);

    private TimelineItem? Item(Entity note)
    {
        if (Editor().GetComponent<TimelineFrame>().Scene is not { } scene)
            return null;
        foreach (TimelineItem item in scene.Items)
            if (item.Ref is Entity e && e == note)
                return item;
        return null;
    }
}
