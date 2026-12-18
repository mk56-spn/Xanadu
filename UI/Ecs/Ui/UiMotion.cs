using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Timeline;
using Xanadu.Core.Tweens;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// How a node comes and goes: where it is when gone, as against where it rests — slid by <see cref="Offset"/>, at
/// <see cref="Opacity"/> of its own and <see cref="Scale"/> times its size — and how long the way takes. One recipe
/// serves both directions (<see cref="UiMotions.Enter"/>, <see cref="UiMotions.Leave"/>). It plays as tween layers,
/// so layout never sees it.
/// </summary>
public readonly record struct UiMotion(
    float Seconds,
    Vector2 Offset = default,
    float Opacity = 0f,
    float Scale = 1f,
    EasePreset Ease = EasePreset.CubicOut)
{
    /// <summary>How long things take, so screens carry no timing numbers of their own.</summary>
    public const float Quick = 0.16f;

    public const float Normal = 0.28f;

    public static UiMotion Fade(float seconds = Quick) => new(seconds);

    /// <summary>From <paramref name="offset"/> away, fading in on the way.</summary>
    public static UiMotion Slide(Vector2 offset, float seconds = Normal) => new(seconds, offset);

    /// <summary>Grows from <paramref name="scale"/> of its size, fading in on the way.</summary>
    public static UiMotion Pop(float scale = 0.92f, float seconds = Quick) => new(seconds, Scale: scale);
}

/// <summary>
/// How each kind of thing comes in when it is shown. The controls and popups take these when they are built, so a
/// screen animates nothing itself; <see cref="UiNode.Enters"/> gives one node another, <see cref="UiNode.Still"/> none.
/// All post-layout. (Toasts have their own pair, being timed.)
/// </summary>
public static class UiDefaultMotions
{
    public static readonly UiMotion Tooltip = UiMotion.Fade();

    public static readonly UiMotion Menu = UiMotion.Fade();

    /// <summary>A dropdown's list and options, coming out from under the button.</summary>
    public static readonly UiMotion Dropdown = UiMotion.Slide(new Vector2(0, -8), UiMotion.Quick);

    public static readonly UiMotion Picker = UiMotion.Fade();

    /// <summary>The body of a tab, a fold, a tree branch or a tabbed picker.</summary>
    public static readonly UiMotion Body = UiMotion.Slide(new Vector2(0, -6), UiMotion.Quick);

    public static readonly UiMotion Dialog = UiMotion.Fade(UiMotion.Normal);
}

/// <summary>Played every time the node is shown (<see cref="UiLayout.SetHidden(Entity, bool)"/>).</summary>
public struct UiEnters(UiMotion motion) : IComponent
{
    public UiMotion Motion = motion;
}

/// <summary>Hides the node once the seconds clock reaches <see cref="At"/>.</summary>
public struct HideAt(float at) : IComponent
{
    public float At = at;
}

/// <summary>Bringing nodes in and taking them out.</summary>
public static class UiMotions
{
    private const ushort Move = UiTweenKeys.Motion;
    private const ushort Fade = UiTweenKeys.Motion + 1;
    private const ushort Size = UiTweenKeys.Motion + 2;

    private static readonly ConditionalWeakTable<EntityStore, object> Watched = [];

    /// <summary>
    /// Shows the node and brings it in. From gone it plays the whole way; caught part way out it turns round from
    /// there. Changes the store's structure, so not from inside a query.
    /// </summary>
    public static void Enter(Entity entity, UiMotion motion)
    {
        TweenTarget target = UiTween.Target(entity);
        entity.RemoveComponent<HideAt>();
        UiLayout.SetHidden(entity, false);
        Arrive(target, motion);
    }

    /// <summary>Takes the node out, then hides it. Not from inside a query.</summary>
    public static void Leave(Entity entity, UiMotion motion)
    {
        if (UiLayout.IsHidden(entity) || entity.HasComponent<HideAt>())
            return;

        TweenTarget target = UiTween.Target(entity);
        Clip clip = Clip.FromNow(motion.Seconds).Eased(motion.Ease);
        TweenPool pool = UiTween.Pool;
        if (motion.Offset != Vector2.Zero)
            pool.Fade(target, Tween.MoveBy(motion.Offset, clip).Named(Move), 1f);
        if (motion.Opacity != 1f)
            pool.Fade(target, Tween.FadeOpacity(motion.Opacity, clip).Named(Fade), 1f);
        if (motion.Scale != 1f)
            pool.Fade(target, Tween.ScaleTo(Vector2.One * motion.Scale, clip).Named(Size), 1f);
        entity.AddComponent(new HideAt(clip.End));
    }

    /// <summary>Plays <paramref name="motion"/> every time the node is shown, starting now if it already is.</summary>
    public static void EnterOnShow(Entity entity, UiMotion motion)
    {
        Watch(entity.Store);
        TweenTarget target = UiTween.Target(entity);
        entity.AddComponent(new UiEnters(motion));
        if (!UiLayout.IsHidden(entity))
            Arrive(target, motion);
    }

    /// <summary>
    /// Gives a node its kind's motion for the times it is shown later, nothing playing now: a screen being built (or
    /// rebuilt) doesn't move. A node that has a motion keeps it. Not from inside a query.
    /// </summary>
    public static void Default(Entity entity, UiMotion motion)
    {
        if (entity.IsNull || entity.HasComponent<UiEnters>())
            return;

        Watch(entity.Store);
        UiTween.Target(entity);
        entity.AddComponent(new UiEnters(motion));
    }

    /// <summary>Adds default motion components directly into a create batch to avoid post-create archetype moves.</summary>
    internal static void AddDefault(CreateEntityBatch batch, EntityStore store, UiMotion motion)
    {
        Watch(store);
        batch.Add(new UiTweens(UiTween.Make(store))).Add(new UiEnters(motion));
    }

    /// <summary>Takes away what <see cref="EnterOnShow"/> or <see cref="Default"/> gave, a default included. Not from inside a query.</summary>
    public static void Still(Entity entity)
    {
        entity.RemoveComponent<UiEnters>();
        Forget(entity);
    }

    /// <summary>What a finished leave drops, so the node rests where it belongs when next shown.</summary>
    internal static void Forget(Entity entity)
    {
        TweenTarget target = UiTween.Of(entity);
        UiTween.Pool.Stop(target, Move);
        UiTween.Pool.Stop(target, Fade);
        UiTween.Pool.Stop(target, Size);
    }

    private static void Arrive(TweenTarget target, UiMotion motion)
    {
        Clip clip = Clip.FromNow(motion.Seconds).Eased(motion.Ease);
        if (motion.Offset != Vector2.Zero)
            Arrive(target, Tween.MoveIn(motion.Offset, clip).Named(Move));
        if (motion.Opacity != 1f)
            Arrive(target, Tween.FadeOpacityIn(motion.Opacity, clip).Named(Fade));
        if (motion.Scale != 1f)
            Arrive(target, Tween.Of(TweenChannel.Scale, new Vector4(motion.Scale, motion.Scale, 1f, 1f), clip, 1f, 0f).Named(Size));
    }

    /// <summary>A layer still on its way out turns round; otherwise it plays from gone to rest.</summary>
    private static void Arrive(TweenTarget target, in Tween layer)
    {
        TweenPool pool = UiTween.Pool;
        if (pool.Heading(target, layer.Key) == 1f && pool.Weight(target, layer.Key) < 1f)
            pool.Fade(target, layer, 0f);
        else
            pool.Play(target, layer);
    }

    private static void Watch(EntityStore store)
    {
        if (Watched.TryGetValue(store, out _))
            return;

        Watched.Add(store, new object());
        store.OnTagsChanged += changed =>
        {
            if (changed.OldTags.Has<UiHidden>() && !changed.Tags.Has<UiHidden>() &&
                changed.Entity.TryGetComponent(out UiEnters enters))
            {
                // The target was made with the component, so nothing structural happens here.
                Arrive(UiTween.Of(changed.Entity), enters.Motion);
            }
        };
    }
}
