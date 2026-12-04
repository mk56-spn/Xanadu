using Xanadu.Core;
using Xanadu.Model.Ecs.Components;
using Xanadu.Ui.Ecs;
using System;
using System.Linq;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using Position = Xanadu.Core.Position;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Core.Storage;
using Xanadu.Storage.Levels;

namespace Xanadu.Tests.VisualTests;

public sealed class SongSelectSceneTest : SceneTest
{
    public override string Name => "Song select";
    public override string Slug => "song-select";

    protected override void SetUpSteps()
    {
        // The shipped catalog lists its songs greyed out even without audio, so
        // song select is only empty with a catalog of none. The harness puts
        // the shipped one back before the next test.
        AddStep(
            "use an empty song catalog",
            () => SongStore.Shared = new SongStore(catalogPath: GamePaths.Full("user://no-catalog.json")));
        AddStep("open song select", () => Context.Scenes.Start(SceneKind.SongSelect));
        AddUntilStep(
            "wait for song select",
            () => VisualAssert.IsSceneReady(
                Context,
                SceneKind.SongSelect,
                UiLayers.Menu) &&
                VisualAssert.HasText(Context.Entities, "SONG SELECT"));
        AddAssert(
            "SONG SELECT title exists",
            () => VisualAssert.HasText(Context.Entities, "SONG SELECT"));
        AddAssert(
            "level list has nine rows",
            () => Context.Entities.Query().AllTags(Tags.Get<SongSelectTile>()).Count == 9);
        AddAssert(
            "the empty carousel says so",
            () => VisualAssert.HasText(Context.Entities, "NO LEVELS FOUND"));
        AddAssert(
            "the empty carousel offers to create a level",
            () => VisualAssert.HasText(
                Context.Entities,
                "CREATE A LEVEL IN THE EDITOR"));
        AddStep("click the create level button", ClickCreateLevel);
        AddUntilStep(
            "the editor opens a new level",
            () => Context.Scenes.Current == SceneKind.Editor &&
                  Context.Entities.Query<LevelInfo, FilePath>().Count == 1);
    }

    private void ClickCreateLevel()
    {
        foreach (Entity entity in Context.Entities.Query<Text>().ToEntityList())
        {
            if (entity.GetComponent<Text>().Value !=
                "CREATE A LEVEL IN THE EDITOR")
            {
                continue;
            }

            Context.Pointer.Click(UiTransform.WorldPosition(entity));
            return;
        }
    }
}
