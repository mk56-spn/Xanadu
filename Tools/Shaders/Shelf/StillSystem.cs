using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using MoonWorks.Graphics;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Canvas;
using Color = Xanadu.Core.Maths.Color;
using Handle = Xanadu.Core.Maths.Handle;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// Lab effects (raymarchers and the like) are too heavy to draw live in the grid on every frame, so each gets a
/// <see cref="Still"/>: drawn into a frame-sized texture for <see cref="Frames"/> frames when the tool opens or the
/// stack is saved, then left as it is. Each frame counts the live ones down and stops those that reach 0.
/// </summary>
internal sealed class StillSystem(CanvasRenderer renderer, CanvasTree canvas, uint width, uint height) : QuerySystem<Still>
{
    /// <summary>Frames a still is drawn for (its update fills its state first), then it stops.</summary>
    private const int Frames = 4;

    /// <summary>Gives <paramref name="stack"/> a still, drawing now; the texture its card shows.</summary>
    public Handle Make(Entity stack)
    {
        string path = Shelf.PathOf(stack);
        Texture target = renderer.CreateTarget("still " + path);
        Handle texture = canvas.MintHandle();
        renderer.Textures[texture.Id] = target;
        stack.AddComponent(new Still { Target = target });
        Redraw(stack);
        return texture;
    }

    /// <summary>Draws the stack's still again, from its path: the whole frame, so the effect keeps its own coordinates. Nothing for a stack without one.</summary>
    public void Redraw(Entity stack)
    {
        if (!stack.TryGetComponent(out Still still))
            return;
        Handle root = still.Left > 0 ? still.Root : canvas.CreateItem();
        CanvasServer.Current.Clear(root);
        CanvasServer.Current.AddRect(root, new Rect2(0, 0, width, height), new Color(1, 1, 1));
        CanvasServer.Current.SetMaterial(root, new CanvasMaterial(Shelf.PathOf(stack)));
        if (still.Left == 0)
            renderer.AddOffscreen(canvas.Item(root)!, still.Target);
        stack.GetComponent<Still>() = still with { Root = root, Left = Frames };
    }

    protected override void OnUpdate() => Query.Each(new Settle(renderer, canvas));

    /// <summary>Counts each live still down; one that reaches 0 stops drawing.</summary>
    private readonly record struct Settle(CanvasRenderer Renderer, CanvasTree Canvas) : IEach<Still>
    {
        public void Execute(ref Still still)
        {
            if (still.Left == 0)
                return;
            if (--still.Left > 0)
                return;
            if (Canvas.Item(still.Root) is { } root)
                Renderer.RemoveOffscreen(root);
            Canvas.Free(still.Root);
            still.Root = default;
        }
    }
}
