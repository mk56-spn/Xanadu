using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Tests.VisualTests;

/// <summary>
/// F3's GPU tab over the main menu: the host's GPU world, its entities grouped by archetype, drawn on the GPU
/// (Docs/xslang/spine.md §8.7). Picking the tab shows the viewer's texture; nothing about the world comes back.
/// </summary>
public sealed class GpuWorldSceneTest : SceneTest
{
    public override string Name => "F3 GPU world";
    public override string Slug => "gpu-world";

    protected override void SetUpSteps()
    {
        AddStep("open main menu", () => Context.Scenes.Start(SceneKind.Main));
        AddUntilStep("wait for main menu", () => VisualAssert.IsSceneReady(Context, SceneKind.Main, UiLayers.Menu));
        AddStep("press F3", () => Context.Keyboard.Press(DebugKeys.Ecs));
        AddWaitStep("hold", 2);
        AddStep("release F3", () => Context.Keyboard.Release(DebugKeys.Ecs));
        AddUntilStep("the GPU tab is there", () => !Tab().IsNull);
        AddStep("pick it", () => Context.Pointer.Click(UiTransform.WorldPosition(Tab())));
        AddWaitStep("hold", 2);
        AddStep("release", () => Context.Pointer.Release());
        AddUntilStep("the viewer is up", () => Viewer() is { IsNull: false, Enabled: true });
        AddWaitStep("let it draw", 30);
    }

    private Entity Tab() =>
        Context.Entities.Query<Text>().ToEntityList().FirstOrDefault(e => e.GetComponent<Text>().Value == "GPU" && e.Tags.Has<ButtonVisual>());

    private Entity Viewer() =>
        Context.Entities.Query<UiImage>().WithDisabled().ToEntityList().FirstOrDefault(e => e.HasComponent<PointerAt>());
}
