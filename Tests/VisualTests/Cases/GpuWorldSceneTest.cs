using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Tests.VisualTests;

/// <summary>
/// F3 over the main menu: it opens on the GPU tab, which says no GPU world is running there (the menus are still CPU
/// ECS UI), and the ECS tab beside it shows the CPU side.
/// </summary>
public sealed class GpuWorldSceneTest : SceneTest
{
    public override string Name => "F3 debug panels";
    public override string Slug => "gpu-world";

    protected override void SetUpSteps()
    {
        AddStep("open main menu", () => Context.Scenes.Start(SceneKind.Main));
        AddUntilStep("wait for main menu", () => VisualAssert.IsSceneReady(Context, SceneKind.Main, UiLayers.Menu));
        AddStep("press F3", () => Context.Keyboard.Press(DebugKeys.Ecs));
        AddWaitStep("hold", 2);
        AddStep("release F3", () => Context.Keyboard.Release(DebugKeys.Ecs));
        AddUntilStep("it opens on the GPU tab", () => Shows("F3 GPU ECS DEBUG"));
        AddAssert("no world is running", () => Shows("No GPU world is running here. The ECS tab has the CPU side."));
        AddStep("pick ECS", () => Context.Pointer.Click(UiTransform.WorldPosition(Tab())));
        AddWaitStep("hold", 2);
        AddStep("release", () => Context.Pointer.Release());
        AddUntilStep("the ECS panels are up", () => Shows("F3 ECS DEBUG"));
        AddWaitStep("let it draw", 30);
    }

    private Entity Tab() =>
        Context.Entities.Query<Text>().ToEntityList().FirstOrDefault(e => e.GetComponent<Text>().Value == "ECS" && e.Tags.Has<ButtonVisual>());

    private bool Shows(string text) =>
        Context.Entities.Query<Text>().ToEntityList().Any(e => e.GetComponent<Text>().Value == text);
}
