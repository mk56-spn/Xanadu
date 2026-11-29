using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Tweens;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// A drawn node's <see cref="ResidentPaint"/>: the theme in force and the state tags its paints resolve with on the
/// GPU (<see cref="UiPaint"/>). Hover isn't here: the canvas finds it and lights the row itself. A focused text field
/// counts as picked: its field role shows the focused colour.
/// </summary>
internal static class UiNodePaint
{
    /// <summary>The tags a node's paints follow: a change to any of them is sent as a repaint, never a restructure.</summary>
    public static readonly Tags StateTags = Tags.Get<Pressed, Picked, UiDisabled, TextFieldFocused>();

    /// <summary>The theme row in force at <paramref name="entity"/>: its own scope's, else <paramref name="inherited"/>.</summary>
    public static uint ThemeOf(Entity entity, uint inherited) =>
        entity.TryGetComponent(out UiThemeScope scope) && scope.Roles is not null ? (uint)UiThemes.IndexOf(scope.Roles) : inherited;

    /// <summary>The paint for <paramref name="entity"/> now, after <paramref name="was"/>.</summary>
    public static ResidentPaint Next(Entity entity, ResidentPaint was, uint theme)
    {
        Tags tags = entity.Tags;
        uint state = (tags.Has<Pressed>() ? ResidentPaint.Pressed : 0) |
                     (tags.Has<Picked>() || tags.Has<TextFieldFocused>() ? ResidentPaint.Picked : 0) |
                     (tags.Has<UiDisabled>() ? ResidentPaint.Disabled : 0);
        if (state == was.State && theme == was.Theme)
            return was;

        // A press from the keyboard; the pointer's own presses and its hover are the canvas's (resolve.slang).
        float pressAt = was.PressAt;
        if ((state & ResidentPaint.Pressed) != 0 && (was.State & ResidentPaint.Pressed) == 0)
            pressAt = ClipClocks.Seconds;
        return new ResidentPaint(theme, state, was.HoverAt, pressAt);
    }
}
