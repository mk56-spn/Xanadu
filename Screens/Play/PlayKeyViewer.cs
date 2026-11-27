using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Model.Settings;
using Xanadu.Storage.Settings;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Core.Theme.UiMetrics;

namespace Xanadu.Screens.Play;

/// <summary>
/// The key viewer along the bottom of play: one cell per key in keyboard order,
/// its key and what it does, lit while it is held (<see cref="PlayKeyViewerSystem"/>),
/// so what a replay or autoplay presses can be watched. What a key does follows
/// the character played as (<see cref="PlayKeyViewerSystem"/> rewrites it on a switch).
/// </summary>
internal static class PlayKeyViewer
{
    /// <summary>The keys left to right as the default binds sit on the keyboard: S D F, Space, J K L.</summary>
    private static readonly KeybindAction[] Order =
    [
        KeybindAction.Action1, KeybindAction.Action3, KeybindAction.Left,
        KeybindAction.Action2,
        KeybindAction.Right, KeybindAction.Up, KeybindAction.Down,
    ];

    private const float CellWidth = Control.Xl * 2f;

    public static void Build(EntityStore entities, Entity root, KeybindSettings keybinds, IVisualItemFactory? visuals)
    {
        UiNode ui = UiNode.Layer(entities, root, UiLayers.PlayHud, visuals, UiStage.Full).Theme(UiThemes.Hud);
        ui.Page().Add(new Row(gap: Space.Sm, style: n => n.Anchor(UiEdge.Bottom, Space.Xxl * 2f))
        {
            Order.Select(action => Cell(action, keybinds)),
        });
    }

    private static UiSpec Cell(KeybindAction action, KeybindSettings keybinds) =>
        new Column(width: CellWidth, pad: Space.Sm, gap: Space.Xxs, cross: Cross.Center, tone: Tone.Secondary,
            style: n => n.With(new BoundKey(action)))
        {
            new Label(KeybindActions.KeyLabel(keybinds.Get(action)), UiType.Label, bold: true),
            new Label(Does(action, Fighter.Lancer), UiType.Caption, ink: Ink.Dim),
        };

    /// <summary>What a key does as <paramref name="fighter"/>, short: a spear poke's way, the ranger's reach, or a dash's way.</summary>
    public static string Does(KeybindAction action, Fighter fighter) => (action, fighter) switch
    {
        (KeybindAction.Action1, Fighter.Ranger) => "NEAR",
        (KeybindAction.Action3, Fighter.Ranger) => "MID",
        (KeybindAction.Action2, Fighter.Ranger) => "FAR",
        (KeybindAction.Action1, _) => "POKE ↖",
        (KeybindAction.Action2, _) => "POKE ↑",
        (KeybindAction.Action3, _) => "POKE ↗",
        (KeybindAction.Left, _) => "DASH ←",
        (KeybindAction.Right, _) => "DASH →",
        (KeybindAction.Up, _) => "DASH ↑",
        (KeybindAction.Down, _) => "DASH ↓",
        _ => "",
    };
}
