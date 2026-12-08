using System;
using System.Linq;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using Position = Xanadu.Core.Position;

namespace Xanadu.Tests.VisualTests;

/// <summary>Structural regression cases for the ECS screens.</summary>
public static class SceneTestCatalog
{
    public static IReadOnlyList<SceneTest> All { get; } = new SceneTest[]
    {
        new ProfilesSceneTest(),
        new ProfileEditSceneTest(),
        new ProfileTintSceneTest(),
        new ProfilePickerSceneTest(),
        new EditorTimelineSceneTest(),
        new MainMenuSceneTest(),
        new UiTreeSceneTest(click: false),
        new UiTreeSceneTest(click: true),
        new GpuWorldSceneTest(),
        new SongSelectSceneTest(),
        new EditorWaveformSceneTest(),
        new SettingsSceneTest(),
        new OffsetWizardSceneTest(),
        new ResultsSceneTest(),
        new RestartSceneTest(),
        new EditorHelpSceneTest(),
        new EditorViewSceneTest(),
        new NoteGlowSceneTest(),
        new PlaySkipSceneTest(),
        new EditorExitMenuSceneTest(),
        new PauseSceneTest(),
    };
}
