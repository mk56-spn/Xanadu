using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Tweens;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// A drawn node's <see cref="ResidentPaint"/>: the theme in force and the state tags its paints resolve with on the
/// GPU (<see cref="UiPaint"/>). Only a change of state is timed here, so the GPU can fade the hover and the flash from
/// the frame's clock on its own. A focused text field counts as picked: its field role shows the focused colour.
/// </summary>
internal static class UiNodePaint
{
    /// <summary>The tags a node's paints follow: a change to any of them is sent as a repaint, never a restructure.</summary>
    public static readonly Tags StateTags = Tags.Get<Hovered, Pressed, Picked, UiDisabled, TextFieldFocused>();

    /// <summary>The theme row in force at <paramref name="entity"/>: its own scope's, else <paramref name="inherited"/>.</summary>
    public static uint ThemeOf(Entity entity, uint inherited) =>
        entity.TryGetComponent(out UiThemeScope scope) && scope.Roles is not null ? (uint)UiThemes.IndexOf(scope.Roles) : inherited;

    /// <summary>
    /// The paint for <paramref name="entity"/> now, after <paramref name="was"/>: a hover that turned round starts its
    /// fade from where the old one had got to, and a new press starts the flash.
    /// </summary>
    public static ResidentPaint Next(Entity entity, ResidentPaint was, uint theme)
    {
        Tags tags = entity.Tags;
        uint state = (tags.Has<Hovered>() ? ResidentPaint.Hovered : 0) | (tags.Has<Pressed>() ? ResidentPaint.Pressed : 0) |
                     (tags.Has<Picked>() || tags.Has<TextFieldFocused>() ? ResidentPaint.Picked : 0) |
                     (tags.Has<UiDisabled>() ? ResidentPaint.Disabled : 0);
        if (state == was.State && theme == was.Theme)
            return was;

        float now = ClipClocks.Seconds;
        float hoverAt = was.HoverAt, pressAt = was.PressAt;
        bool hovered = (state & ResidentPaint.Hovered) != 0, wasHovered = (was.State & ResidentPaint.Hovered) != 0;
        if (hovered != wasHovered)
        {
            float seconds = UiThemes.All[theme].HoverSeconds;
            float since = Math.Clamp((now - was.HoverAt) / seconds, 0f, 1f);
            float level = wasHovered ? since : 1f - since;
            hoverAt = now - (hovered ? level : 1f - level) * seconds;
        }

        if ((state & ResidentPaint.Pressed) != 0 && (was.State & ResidentPaint.Pressed) == 0)
            pressAt = now;
        return new ResidentPaint(theme, state, hoverAt, pressAt);
    }
}
