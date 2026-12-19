using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Core.Timeline;
using Xanadu.Core.Tweens;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Layout;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiAnimationTests
{
    private struct Gauge : IComponent
    {
        public float Level;
    }

    private static readonly UiProperty<float> Level = UiProperty.Of<Gauge, float>(
        "level", static (in Gauge g) => g.Level, static (ref Gauge g, float v) => g.Level = v);

    private EntityStore _store = null!;
    private SystemRoot _root = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new EntityStore();
        _root = new SystemRoot(_store) { new UiAnimationSystem() };
    }

    [Test]
    public void AnyComponentFieldEasesAndLands()
    {
        Entity entity = _store.CreateEntity(new Gauge());

        UiAnimate.To(entity, Level, 10f, 1f, EasePreset.Linear);
        Step(0.5f);
        Assert.That(entity.GetComponent<Gauge>().Level, Is.EqualTo(5f).Within(0.01f));

        Step(0.6f);
        Assert.That(entity.GetComponent<Gauge>().Level, Is.EqualTo(10f));
        Assert.That(UiAnimate.Heading(entity, Level), Is.Null);
    }

    [Test]
    public void RequestingAgainCarriesOnAndANewValueTurnsFromWhereItIs()
    {
        Entity entity = _store.CreateEntity(new Gauge(), new Rectangle());
        entity.AddTag<LayoutIgnore>();

        UiAnimate.To(entity, Level, 10f, 1f, EasePreset.Linear);
        UiAnimate.To(entity, UiProperties.Size, new Vector2(4, 8), 1f, EasePreset.Linear);
        Step(0.5f);
        UiAnimate.To(entity, Level, 10f, 1f, EasePreset.Linear);
        Step(0.25f);
        Assert.That(entity.GetComponent<Gauge>().Level, Is.EqualTo(7.5f).Within(0.01f));
        Assert.That(entity.GetComponent<Rectangle>().Bounds.Size.Y, Is.EqualTo(6f).Within(0.01f));

        UiAnimate.To(entity, Level, 0f, 1f, EasePreset.Linear);
        Step(0.5f);
        Assert.That(entity.GetComponent<Gauge>().Level, Is.EqualTo(3.75f).Within(0.01f));
    }

    [Test]
    public void ANodeLeavesThenHidesAndEntersAgainWhenShown()
    {
        Entity entity = _store.CreateEntity();
        UiMotions.EnterOnShow(entity, UiMotion.Slide(new Vector2(0, 100), 1f) with { Ease = EasePreset.Linear });
        Step(2f);
        Assert.That(UiTween.Pose(entity).Offset.Y, Is.Zero);

        UiMotions.Leave(entity, UiMotion.Fade(1f));
        Step(0.5f);
        Assert.That(UiLayout.IsHidden(entity), Is.False);

        Step(0.6f);
        Assert.That(UiLayout.IsHidden(entity), Is.True);
        Assert.That(UiTween.Pose(entity).Opacity, Is.EqualTo(1f));

        UiLayout.SetHidden(entity, false);
        Assert.That(UiTween.Pose(entity).Offset.Y, Is.EqualTo(100f).Within(0.01f));
    }

    [Test]
    public void EnteringPartWayOutTurnsRoundFromThere()
    {
        Entity entity = _store.CreateEntity();
        var fade = new UiMotion(1f, Ease: EasePreset.Linear);

        UiMotions.Leave(entity, fade);
        Step(0.5f);
        UiMotions.Enter(entity, fade);

        Assert.That(UiTween.Pose(entity).Opacity, Is.EqualTo(0.5f).Within(0.01f));
        Step(1f);
        Assert.That(UiLayout.IsHidden(entity), Is.False);
        Assert.That(UiTween.Pose(entity).Opacity, Is.EqualTo(1f));
    }

    [Test]
    public void WhatLayoutReadsOnlyAnimatesOutOfTheFlow()
    {
        Entity entity = _store.CreateEntity(new Rectangle());

        Assert.That(
            () => UiAnimate.To(entity, UiProperties.Size, new Vector2(4, 8), 1f),
            Throws.InvalidOperationException);
        entity.AddTag<LayoutIgnore>();
        Assert.That(() => UiAnimate.To(entity, UiProperties.Size, new Vector2(4, 8), 1f), Throws.Nothing);
    }

    [Test]
    public void ADefaultMotionPlaysOnLaterShowsOnlyAndCanBeTakenAway()
    {
        Entity entity = _store.CreateEntity();
        UiMotions.Default(entity, UiMotion.Fade(1f));
        Assert.That(UiTween.Pose(entity).Opacity, Is.EqualTo(1f));

        UiLayout.SetHidden(entity, true);
        UiLayout.SetHidden(entity, false);
        Assert.That(UiTween.Pose(entity).Opacity, Is.Zero);

        UiMotions.Still(entity);
        UiLayout.SetHidden(entity, true);
        UiLayout.SetHidden(entity, false);
        Assert.That(UiTween.Pose(entity).Opacity, Is.EqualTo(1f));
    }

    private void Step(float seconds)
    {
        ClipClocks.SetSeconds(ClipClocks.Seconds + seconds);
        _root.Update(new UpdateTick(seconds, 0));
    }
}
