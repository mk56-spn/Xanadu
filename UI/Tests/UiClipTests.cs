using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Core.Keys;
using Xanadu.Core.Timeline;
using Xanadu.Core.Tweens;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Layout;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiClipTests
{
    private EntityStore _store = null!;
    private SystemRoot _root = null!;
    private Entity _panel;
    private Entity _title;

    [SetUp]
    public void SetUp()
    {
        _store = new EntityStore();
        _root = new SystemRoot(_store) { new UiClipSystem() };
        _panel = _store.CreateEntity();
        Entity row = _store.CreateEntity();
        _title = _store.CreateEntity(new EntityName("title"), new Rectangle(new Rect2(-50, -10, 100, 20)));
        _title.AddTag<LayoutIgnore>();
        _panel.AddChild(row);
        row.AddChild(_title);
    }

    [Test]
    public void KeysPoseNamedNodesAndSetTheirPropertiesThenHoldTheEnd()
    {
        KeyClip clip = new KeyClip()
            .Keyed("", PoseFields.Opacity, EasePreset.Linear, (0f, 0f), (1f, 1f))
            .Keyed("title", PoseFields.Y, EasePreset.Linear, (0f, -40f), (1f, 0f))
            .Keyed("title", "size.x", EasePreset.Linear, (0f, 100f), (1f, 300f));

        UiClips.Play(_panel, clip);
        Assert.That(UiTween.Pose(_panel).Opacity, Is.Zero);
        Assert.That(UiTween.Pose(_title).Offset.Y, Is.EqualTo(-40f));

        Step(0.5f);
        Assert.That(UiTween.Pose(_panel).Opacity, Is.EqualTo(0.5f).Within(0.01f));
        Assert.That(UiTween.Pose(_title).Offset.Y, Is.EqualTo(-20f).Within(0.01f));
        Assert.That(_title.GetComponent<Rectangle>().Bounds.Size, Is.EqualTo(new Vector2(200f, 20f)));

        Step(1f);
        Assert.That(_panel.HasComponent<KeyPlayback>(), Is.False);
        Assert.That(UiTween.Pose(_panel).Opacity, Is.EqualTo(1f));
        Assert.That(_title.GetComponent<Rectangle>().Bounds.Size.X, Is.EqualTo(300f));
    }

    [Test]
    public void ADelayedClipWaitsOnItsFirstKeysAndStoppingLiftsThePose()
    {
        KeyClip clip = new KeyClip().Keyed("title", PoseFields.X, EasePreset.Linear, (0f, 60f), (1f, 0f));

        UiClips.Play(_panel, clip, delay: 1f);
        Step(0.5f);
        Assert.That(UiTween.Pose(_title).Offset.X, Is.EqualTo(60f));

        UiClips.Stop(_panel);
        Assert.That(UiTween.Pose(_title).Offset.X, Is.Zero);
    }

    [Test]
    public void AFieldNothingDeclaresIsAnError() =>
        Assert.Throws<ArgumentException>(() =>
            UiClips.Play(_panel, new KeyClip().Keyed("", "wobble", EasePreset.Linear, (0f, 1f))));

    private void Step(float seconds)
    {
        ClipClocks.SetSeconds(ClipClocks.Seconds + seconds);
        _root.Update(new UpdateTick(seconds, 0));
    }
}
