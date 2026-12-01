using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Logic.Animator.Commands;
using Xanadu.Model.Animator.Intents;
using Xanadu.Screens.Settings;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Screens.Animator;

/// <summary>
/// The animator header's two action menus, FILE and CLIP: lists of options that each send one animator
/// <see cref="Intent"/>, plus FILE's LOOK… for the tools' shared look window (<see cref="LookSystem"/>).
/// </summary>
internal static class AnimatorActionMenus
{
    /// <summary>The file menu floats above the panels, so it lives on the menu layer.</summary>
    public static void File(UiBuilder menu, Entity fileButton) =>
        Build(menu, fileButton,
        [
            ("SAVE", new Save()),
            ("LOAD", new Load()),
            ("NEW", new NewSkeleton()),
            ("NEW: HUMANOID", new NewFromTemplate(Xanadu.Model.Animation.RigTemplateKind.Humanoid)),
            ("NEW: CHIBI", new NewFromTemplate(Xanadu.Model.Animation.RigTemplateKind.Chibi)),
            ("NEW: FLOATING", new NewFromTemplate(Xanadu.Model.Animation.RigTemplateKind.Floating)),
            ("NEW: WEAPON", new NewFromTemplate(Xanadu.Model.Animation.RigTemplateKind.WeaponProp)),
            ("FILE INFO…", new OpenInfo()),
            ("CLOSE EDITOR", new CloseEditor()),
        ],
        ("LOOK…", UiCommand.Of(LookCommand.Toggle), "The tools' look: interface and code themes, and any colour set by hand"));

    /// <summary>
    /// The CLIP menu holds the clip edits that are not part of playing or previewing: a new clip, its length,
    /// clearing its keys and deleting it.
    /// </summary>
    public static void Clip(UiBuilder menu, Entity configButton) =>
        Build(menu, configButton,
        [
            ("NEW CLIP…", new OpenNewClip(Copy: false)),
            ("LENGTH…", new OpenClipLength()),
            ("CLEAR KEYS", new ClearClipKeys()),
            ("DELETE CLIP", new DeleteClip()),
        ]);

    /// <summary>
    /// A header button that drops a list of <see cref="Intent"/> options, then <paramref name="last"/> when given: an
    /// option whose press is a <see cref="UiCommand"/> another system hears. The list comes from
    /// <see cref="UiBuilder.DropdownList"/>, which keeps it out of the layout pass; without that the container layout
    /// collapses it.
    /// </summary>
    private static void Build(
        UiBuilder menu,
        Entity button,
        (string Label, IIntent Kind)[] entries,
        (string Label, UiCommand Command, string Tip)? last = null)
    {
        List<string> labels = [.. entries.Select(entry => entry.Label)];
        if (last is { } more)
            labels.Add(more.Label);
        UiDropdownControl dropdown = menu.DropdownList(button, labels);
        for (int i = 0; i < entries.Length; i++)
        {
            dropdown.Options[i].AddComponent(new Intent(entries[i].Kind));
            AnimatorTooltips.Attach(dropdown.Options[i], entries[i].Kind);
        }

        if (last is { } command)
        {
            Entity option = dropdown.Options[entries.Length];
            option.AddComponent(command.Command);
            option.AddComponent(new UiTooltip(command.Tip));
        }
    }
}
