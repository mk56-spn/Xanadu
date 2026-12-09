using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Screens.SongSelect;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Screens.Shared;

/// <summary>Builds the backgrounds that scenes share, outside any scene root.</summary>
public static class SceneBackgrounds
{
    /// <summary>How strongly the background's notes glow gold.</summary>
    private const float BackgroundGlow = 0.9f;

    /// <summary>Builds the layer for a background; it has no parent scene to die with.</summary>
    public static Entity Build(
        EntityStore entities,
        SceneBackgroundKind kind,
        IVisualItemFactory? visuals = null)
    {
        UiNode ui = UiNode.Layer(entities, default, UiLayers.MenuBackground, visuals);
        if (kind == SceneBackgroundKind.Menu)
            ui.Entity.AddTag<MenuBackground>();

        Entity fill = ui.Rect(SceneUi.BackgroundColor).Cover().Below().Entity;
        bool loadAssets = visuals.LoadsAssets;
        if (SongSelectScene.NoteMaterial(loadAssets, aspect: 1920f / 1080f, zoom: 1f, instance: "background") is { } material)
        {
            // Black behind the notes; their golden halo carries the warmth.
            material.Set("glow", BackgroundGlow);
            fill.AddComponent(new UiMaterial(material));
            fill.AddTag<SpectrumEnergy>();
        }

        return ui.Entity;
    }
}
