using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>Keeps every <see cref="PointerAt"/> on the live pointer, through its node's <see cref="PointerIn"/>.</summary>
public sealed class PointerAtSystem(IPointerInputSource pointer) : QuerySystem<PointerAt, PointerIn>
{
    protected override void OnUpdate() => Query.Each(new Follow(pointer.Read()));

    private readonly struct Follow(PointerInput input) : IEach<PointerAt, PointerIn>
    {
        public void Execute(ref PointerAt at, ref PointerIn pointing)
        {
            at.Fraction = pointing.At(input.Position);
            at.Over = pointing.Over(input.Position);
            at.Held = input.Pressed;
        }
    }
}
