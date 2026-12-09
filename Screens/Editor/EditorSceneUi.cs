using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Model.Ecs.Components;
using Xanadu.Screens.Shared;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Screens.Editor;

/// <summary>The small UI builders every editor panel shares: labels, sections, dropdowns and text.</summary>
internal static class EditorSceneUi
{
    internal static UiNode ToolSection(UiNode panel, float width, EditorPlacementMode[] modes) =>
        panel.Column()
            .Width(width)
            .AutoHeight()
            .Gap(UiTheme.ContainerSpacing)
            .Main(StackMainAlignment.Start)
            .With(new EditorToolSection(modes));

    /// <summary>A thin rule between two settings in a sidebar column.</summary>
    internal static void Separator(UiNode parent, float width) =>
        parent.Rect(Palette.BorderStrong, size: new Vector2(width, 1));

    internal static Entity SidebarLabel(
        UiNode parent,
        string text,
        float width,
        int fontSize) =>
        parent.Text(text, fontSize, SceneUi.DimTextColor, TextAlign.Center)
            .Size(width, fontSize + 10);

    internal static Entity HudText(
        UiNode parent,
        Vector2 center,
        Vector2 size,
        string text,
        int fontSize,
        Color color) =>
        parent.Text(text, fontSize, color)
            .Size(size)
            .At(center);
}
