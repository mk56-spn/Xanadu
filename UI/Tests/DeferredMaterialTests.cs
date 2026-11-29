using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class DeferredMaterialTests : EcsSystemTest
{
    private bool _ready;
    private System.Func<CanvasMaterial, bool> _host = null!;

    protected override void OnEcsSetUp()
    {
        _host = HostPlatform.MaterialReady;
        HostPlatform.MaterialReady = _ => _ready;
        Root.Add(new DeferredMaterialSystem());
    }

    [TearDown]
    public void RestoreHost() => HostPlatform.MaterialReady = _host;

    [Test]
    public void ADeferredBoxSpinsUntilItsMaterialIsReady()
    {
        UiNode layer = UiNode.Layer(Store, default, UiLayers.Base, HostPlatform.Visuals, UiStage.Full);
        UiNode box = layer.Deferred(new CanvasMaterial("Assets/Shaders/Anything"), new Vector2(200, 100));

        Frame();
        Assert.That(box.Entity.HasComponent<UiMaterial>(), Is.False);
        Assert.That(box.Entity.ChildCount, Is.EqualTo(1), "the spinner");

        _ready = true;
        Frame();
        Assert.That(box.Entity.HasComponent<UiMaterial>(), Is.True);
        Assert.That(box.Entity.ChildCount, Is.Zero);
    }
}
