using Friflo.Engine.ECS;
using Xanadu.Core.Keys;
using Xanadu.Core.Tweens;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A keyed clip playing on this node and the named nodes under it, from <see cref="Start"/> on the clip's own clock.
/// </summary>
public struct KeyPlayback(KeyClip clip, float start) : IComponent
{
    public KeyClip Clip = clip;
    public float Start = start;
}

/// <summary>
/// Keyed clips (<see cref="KeyClip"/>, the animator's and the level groups' keys) on UI. A channel's node is "" for
/// the node played on, or the <see cref="EntityName"/> of anything under it (<see cref="UiNode.Named"/>). Its field
/// is a pose field (<see cref="PoseFields"/>), laid over the node as a tween layer so layout never sees it, or a
/// <see cref="UiProperty"/> by name, which takes the value's place: <c>"size.x"</c>, <c>"text colour.a"</c>,
/// <c>"shape stroke width"</c>.
/// </summary>
public static class UiClips
{
    private const ushort Move = UiTweenKeys.Clip;
    private const ushort Turn = UiTweenKeys.Clip + 1;
    private const ushort Size = UiTweenKeys.Clip + 2;
    private const ushort Fade = UiTweenKeys.Clip + 3;

    /// <summary>
    /// Plays <paramref name="clip"/> on <paramref name="root"/>, <paramref name="delay"/> from now (it holds its first
    /// keys until then), in place of whatever was playing there. A clip that doesn't loop ends on its last values and
    /// stays there. Not from inside a query.
    /// </summary>
    public static void Play(Entity root, KeyClip clip, float delay = 0f)
    {
        Stop(root);
        root.AddComponent(new KeyPlayback(clip, Now(clip) + delay));
        Show(root, clip, 0f);
    }

    /// <summary>Ends the playback and lifts its pose; properties keep what they were last keyed to.</summary>
    public static void Stop(Entity root)
    {
        root.RemoveComponent<KeyPlayback>();
        Lift(root);
    }

    /// <summary>The node as the clip has it at <paramref name="time"/>, for scrubbing. Not from inside a query.</summary>
    public static void Show(Entity root, KeyClip clip, float time)
    {
        CommandBuffer buffer = root.Store.GetCommandBuffer();
        Show(root, "", clip, clip.Wrap(time), buffer);
        buffer.Playback();
    }

    /// <summary>One frame of a playback: shows it, and ends it once it has run out.</summary>
    internal static void Step(Entity root)
    {
        KeyPlayback playback = root.GetComponent<KeyPlayback>();
        KeyClip clip = playback.Clip;
        float time = Math.Max(0f, Now(clip) - playback.Start);
        bool over = !clip.Loop && time >= clip.Duration;
        Show(root, clip, over ? clip.Duration : time);
        if (over)
            root.RemoveComponent<KeyPlayback>();
    }

    private static float Now(KeyClip clip) =>
        ClipClocks.At(clip.Clock == KeyClock.Song ? ClipClock.Beats : ClipClock.Seconds);

    private static void Show(Entity entity, string? name, KeyClip clip, float time, CommandBuffer buffer)
    {
        if (name is not null)
            ShowNode(entity, name, clip, time, buffer);

        foreach (Entity child in entity.ChildEntities)
            Show(child, child.TryGetComponent(out EntityName named) ? named.value : null, clip, time, buffer);
    }

    private static void ShowNode(Entity entity, string name, KeyClip clip, float time, CommandBuffer buffer)
    {
        Vector2 offset = Vector2.Zero;
        float turn = 0f, scale = 1f, opacity = 1f;
        bool moves = false, turns = false, sizes = false, fades = false;

        foreach (KeyChannel channel in clip.Channels)
        {
            if (channel.Address.Node != name || channel.Address.Part.Length > 0 || channel.Keys.Count == 0)
                continue;

            float value = channel.Sample(time);
            switch (channel.Address.Field)
            {
                case PoseFields.X: (offset.X, moves) = (value, true); break;
                case PoseFields.Y: (offset.Y, moves) = (value, true); break;
                case PoseFields.Rotation: (turn, turns) = (value, true); break;
                case PoseFields.Scale: (scale, sizes) = (value, true); break;
                case PoseFields.Opacity: (opacity, fades) = (value, true); break;
                default: UiProperties.Set(entity, channel.Address.Field, value, buffer); break;
            }
        }

        if (!(moves || turns || sizes || fades))
            return;

        TweenTarget target = UiTween.Target(entity);
        TweenPool pool = UiTween.Pool;
        if (moves)
            pool.Hold(target, Move, TweenChannel.Offset, new Vector4(offset.X, offset.Y, 0f, 0f));
        if (turns)
            pool.Hold(target, Turn, TweenChannel.Rotation, new Vector4(turn, 0f, 0f, 0f));
        if (sizes)
            pool.Hold(target, Size, TweenChannel.Scale, new Vector4(scale, scale, 1f, 1f));
        if (fades)
            pool.Hold(target, Fade, TweenChannel.Opacity, new Vector4(opacity, 0f, 0f, 0f));
    }

    private static void Lift(Entity entity)
    {
        TweenTarget target = UiTween.Of(entity);
        for (ushort layer = Move; layer <= Fade; layer++)
            UiTween.Pool.Stop(target, layer);

        foreach (Entity child in entity.ChildEntities)
            Lift(child);
    }
}
