using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class ScrollSystemTests
{

    [Test]
    public void WithNoViewportUnderThePointerTheWheelIsLeftForTheHost()
    {
        var store = new EntityStore();
        Entity viewport = Viewport(store, 1);
        var pointer = new Pointer { Notches = -1, Position = new Vector2(1500, 900) };
        var root = new SystemRoot(store);
        root.Add(new ScrollSystem(pointer, pointer));

        root.Update(new UpdateTick(1f / 60f, 0));

        Assert.That(pointer.Notches, Is.EqualTo(-1));
        Assert.That(viewport.GetComponent<ScrollOffset>().Value, Is.Zero);
    }

    private sealed class Pointer : IPointerInputSource, IWheelSource
    {
        public Vector2 Position = new(500, 300);

        public int Notches { get; set; }

        public bool Control => false;

        public bool Shift => false;

        public PointerInput Read() => new(Position, false);

        public int TakeWheel()
        {
            int notches = Notches;
            Notches = 0;
            return notches;
        }
    }

    private static Entity Viewport(EntityStore store, int layerZ)
    {
        Entity layer = store.CreateEntity(new Layer(layerZ));
        Entity content = store.CreateEntity(
            new Position(Vector2.Zero),
            new Rectangle(new Rect2(-100, -500, 200, 1000)));
        Entity viewport = store.CreateEntity(
            new Position(new Vector2(500, 300)),
            new Rectangle(new Rect2(-100, -100, 200, 200)),
            new ScrollOffset());
        viewport.AddChild(content);
        layer.AddChild(viewport);
        return viewport;
    }
}
