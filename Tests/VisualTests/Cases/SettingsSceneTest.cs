using Xanadu.Model.Ecs.Components;
using System;
using System.Linq;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using Position = Xanadu.Core.Position;
using Xanadu.Model.Settings;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Logic.Settings;

namespace Xanadu.Tests.VisualTests;

public sealed class SettingsSceneTest : SceneTest
{
    public override string Name => "Settings keybinds";
    public override string Slug => "settings";

    protected override void SetUpSteps()
    {
        AddStep("open settings", () => Context.Scenes.Start(SceneKind.Settings));
        AddUntilStep(
            "wait for settings ECS",
            // Settings draws its own page; it shares no menu background.
            () => Context.Scenes.Current == SceneKind.Settings &&
                  VisualAssert.HasLayer(
                      Context.Entities,
                      UiLayers.Menu) &&
                  VisualAssert.HasText(Context.Entities, KeybindActions.LabelFor(KeybindAction.Left)));
        AddAssert(
            "SETTINGS title exists",
            () => VisualAssert.HasText(Context.Entities, "SETTINGS"));
        AddAssert(
            "KEYBINDS heading exists",
            () => VisualAssert.HasText(Context.Entities, "KEYBINDS"));
        AddAssert(
            "VSync control exists",
            () => Commands(SettingsEntrance.VSync).Count() == 1);
        AddAssert(
            "VSync state is shown",
            () => VisualAssert.HasText(Context.Entities, "V-SYNC: ON") ||
                  VisualAssert.HasText(Context.Entities, "V-SYNC: OFF"));
        AddAssert(
            "seven keybind rows exist",
            () => KeybindButtons().Count() == KeybindActions.All.Length);
        AddAssert(
            "keybinds are on the content layer",
            KeybindsAreOnContentLayer);
        AddAssert(
            "keybinds live inside the content layer",
            KeybindsAreInsideContent);
        AddAssert(
            "keybinds are animated",
            KeybindsAreAnimated);
        AddAssert(
            "keybind rectangles are non-empty",
            KeybindRectanglesAreNonEmpty);
    }

    private bool KeybindsAreOnContentLayer()
    {
        foreach (Entity button in KeybindButtons())
        {
            if (button.GetComponent<Drawable>().ZIndex != UiLayers.Menu)
                return false;
        }

        return true;
    }

    /// <summary>
    /// The keybinds hang off the card's grid now, so "inside the content layer"
    /// means an ancestor, not the direct parent.
    /// </summary>
    private bool KeybindsAreInsideContent()
    {
        Entity content = VisualAssert.LayerAt(
            Context.Entities,
            UiLayers.Menu);

        if (content.IsNull)
            return false;

        foreach (Entity button in KeybindButtons())
        {
            Entity parent = button.Parent;
            bool inside = false;

            while (!parent.IsNull)
            {
                if (parent.Id == content.Id)
                {
                    inside = true;
                    break;
                }

                parent = parent.Parent;
            }

            if (!inside)
                return false;
        }

        return true;
    }

    private bool KeybindsAreAnimated()
    {
        foreach (Entity button in KeybindButtons())
        {
            if (!button.Tags.Has<ButtonVisual>())
                return false;
        }

        return true;
    }

    private bool KeybindRectanglesAreNonEmpty()
    {
        foreach (Entity button in KeybindButtons())
        {
            Rect2 bounds = button.GetComponent<Laid>().Box;
            if (bounds.Size.X <= 0 || bounds.Size.Y <= 0)
                return false;
        }

        return true;
    }

    /// <summary>Every control sending <paramref name="entrance"/>; the keybind rows all send Rebind, their action as the arg.</summary>
    private IEnumerable<Entity> Commands(SettingsEntrance entrance) =>
        UiCommand.All<SettingsEntrance>(Context.Entities)
            .Where(found => found.Id == entrance)
            .Select(found => found.Entity);

    private IEnumerable<Entity> KeybindButtons() => Commands(SettingsEntrance.Rebind);
}
