using Xanadu.Ui.Ecs;
using Xanadu.Model.Ecs.Components;
using Xanadu.Ui.Ecs.Ui;
using System;
using System.Linq;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using Position = Xanadu.Core.Position;
using Xanadu.Model.Levels;
using Xanadu.Logic.Results;

namespace Xanadu.Tests.VisualTests;

/// <summary>Regression: Retry must rebuild the level from results and pause.</summary>
public sealed class RestartSceneTest : SceneTest
{
    public override string Name => "Retry";
    public override string Slug => "restart";

    protected override void SetUpSteps()
    {
        AddStep("open retry play scene", OpenPlay);
        AddUntilStep(
            "wait for play",
            () => Context.Scenes.Current == SceneKind.Play &&
                  Context.Entities.Query<PlaySession>().Count == 1);

        AddStep("finish play", FinishPlay);
        AddUntilStep(
            "wait for results",
            () => Context.Scenes.Current == SceneKind.Results &&
                  VisualAssert.HasText(Context.Entities, "RETRY"));

        AddStep("click results retry", ClickRetry);
        AddWaitStep("hold results retry", 2);
        AddStep("release results retry", () => Context.Pointer.Release());
        AddUntilStep(
            "restart from results",
            () => Context.Scenes.Current == SceneKind.Play &&
                  Context.Entities.Query<Note>().Count == 2 &&
                  Context.Entities.Query<PlaySession>().ToEntityList()[0]
                      .GetComponent<PlaySession>().Finished == false);
        AddAssert(
            "restarted score is reset",
            () => Context.Entities.Query<ScoreState>().ToEntityList()[0]
                .GetComponent<ScoreState>().ScorePoints == 0);

        AddStep("open pause", () => Context.Scenes.TryBack());
        AddUntilStep(
            "wait for pause retry",
            () => Context.Scenes.Current == SceneKind.Play &&
                  PauseVisible());

        AddStep("click pause retry", ClickRetry);
        AddWaitStep("hold pause retry", 2);
        AddStep("release pause retry", () => Context.Pointer.Release());
        AddUntilStep(
            "restart from pause",
            () => Context.Scenes.Current == SceneKind.Play &&
                  Context.Entities.Query<Note>().Count == 2 &&
                  !PauseVisible());
    }

    private void OpenPlay()
    {
        var song = TestContent.Song("visual-retry", "Retry");
        LevelDocument document = TestContent.Level("Retry Test", song);

        document.Notes.Add(new NoteDocument { TimeMs = 0, X = 200, Y = 300 });
        document.Notes.Add(new NoteDocument { TimeMs = 1_000, X = 600, Y = 500 });

        Context.Scenes.StartPlay(new LevelEntry("memory://retry", document, song));
    }

    private void FinishPlay()
    {
        Entity playfield = Context.Entities.Query<PlaySession>().ToEntityList()[0];
        ref PlaySession session = ref playfield.GetComponent<PlaySession>();
        session.Finished = true;
    }

    /// <summary>Clicks the retry on screen: results' own, or the pause menu's.</summary>
    private void ClickRetry()
    {
        IEnumerable<Entity> retries = UiCommand.All<ResultsEntrance>(Context.Entities)
            .Where(found => found.Id == ResultsEntrance.Retry)
            .Select(found => found.Entity)
            .Concat(UiCommand.All<SceneActionId>(Context.Entities)
                .Where(found => found.Id == SceneActionId.Retry)
                .Select(found => found.Entity));

        // All lists hidden controls too; the one to press is the one showing.
        Entity retry = retries.FirstOrDefault(entity => entity.Enabled);
        if (!retry.IsNull)
            Context.Pointer.Click(UiTransform.WorldPosition(retry));
    }

    private bool PauseVisible()
    {
        return Context.Scenes.PauseOpen;
    }
}
