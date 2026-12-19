using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>One choice in a mutually-exclusive segmented switch (<see cref="UiNode.ModeSwitch"/>).</summary>
public readonly record struct ModeSwitchOption(string Label, Color? Lit = null, string? Tooltip = null, UiCommand? Command = null);

/// <summary>Shared lighting logic for mutually-exclusive mode switches (Animator workspaces, Shader IDE views, …).</summary>
public static class UiModeSwitch
{
    /// <summary>Gap between adjacent buttons in a mode switch.</summary>
    public const float Gap = 2f;

    /// <summary>Lights <paramref name="selected"/> in its accent colour and puts the other buttons back at rest.</summary>
    public static void Select(IReadOnlyList<Entity> buttons, int selected, IReadOnlyList<Color?> lit, Color? rest = null, bool quiet = false)
    {
        for (int i = 0; i < buttons.Count; i++)
        {
            Entity button = buttons[i];
            if (button.IsNull || !button.Tags.Has<ButtonVisual>())
                continue;
            bool on = i == selected;
            if (on && i < lit.Count && lit[i] is { } colour)
            {
                button.RemoveTag<Picked>();
                UiText.SetFill(button, colour);
                UiText.SetColor(button, UiRole.OnChosen);
            }
            else if (!on && rest is { } restColour)
            {
                button.RemoveTag<Picked>();
                UiText.SetFill(button, restColour);
            }
            else if (quiet)
                UiNode.Wrap(button).QuietChosen(on);
            else
                UiNode.Wrap(button).Chosen(on);
        }
    }

    /// <summary>Lights <paramref name="selected"/> using each option's <see cref="ModeSwitchOption.Lit"/> colour.</summary>
    public static void Select(IReadOnlyList<Entity> buttons, int selected, IReadOnlyList<ModeSwitchOption> options, Color? rest = null, bool quiet = false)
    {
        var lit = new Color?[options.Count];
        for (int i = 0; i < options.Count; i++)
            lit[i] = options[i].Lit;
        Select(buttons, selected, lit, rest, quiet);
    }
}

public readonly partial struct UiNode
{
    /// <summary>
    /// A tight row of mutually-exclusive mode buttons where only the active one is lit in its accent colour
    /// (<see cref="UiModeSwitch.Select(IReadOnlyList{Entity}, int, IReadOnlyList{ModeSwitchOption}, Color?, bool)"/>).
    /// </summary>
    public UiNode ModeSwitch(
        IReadOnlyList<ModeSwitchOption> options,
        out Entity[] buttons,
        int selected = 0,
        float? buttonWidth = null,
        float? height = null,
        int type = UiType.Small,
        Color? rest = null,
        bool quiet = false)
    {
        UiNode row = Row().Gap(UiModeSwitch.Gap);
        if (height is { } h)
            row.Size(4, h).AutoWidth();

        buttons = new Entity[options.Count];
        for (int i = 0; i < options.Count; i++)
        {
            ModeSwitchOption option = options[i];
            UiNode button = row.Button(option.Label, type);
            if (rest is null)
                _ = quiet ? button.Quiet() : button.Secondary();
            if (buttonWidth is { } w && height is { } bh)
                button.Size(w, bh);
            else if (buttonWidth is { } bw)
                button.Width(bw);
            else if (height is { } bhOnly)
                button.Height(bhOnly);
            if (option.Tooltip is { Length: > 0 } tip)
                button.Tooltip(tip);
            if (option.Command is { } command)
                button.With(command);
            buttons[i] = button.Entity;
        }

        UiModeSwitch.Select(buttons, selected, options, rest, quiet);
        return row;
    }
}
