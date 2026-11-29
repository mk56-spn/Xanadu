using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>Turns every shown spinner. One appears only after a moment, so a short wait doesn't flash it.</summary>
public sealed class SpinnerDrawSystem(IRectCanvas canvas) : QuerySystem<UiSpinner, Laid, VisualItem>
{
    private const float Delay = 0.12f, TurnsPerSecond = 1.1f, Arc = 0.7f;
    private const int Segments = 32;

    protected override void OnUpdate() => Query.Each(new Turn(canvas, Tick.deltaTime));

    private readonly struct Turn(IRectCanvas canvas, float delta) : IEach<UiSpinner, Laid, VisualItem>
    {
        public void Execute(ref UiSpinner spinner, ref Laid laid, ref VisualItem visual)
        {
            spinner.Age += delta;
            canvas.Clear(visual.Value);
            float size = Math.Min(laid.Box.Size.X, laid.Box.Size.Y);
            float width = size / 9, radius = (size - width) / 2;
            if (spinner.Age < Delay || radius <= 0)
                return;

            Vector2 centre = laid.Box.GetCenter();
            canvas.Anchor(visual.Value, new Vector2(0.5f));
            canvas.DrawCircleOutline(visual.Value, centre, radius, new Color(spinner.Colour, 0.2f), width);
            Span<Vector2> arc = stackalloc Vector2[Segments + 1];
            float from = spinner.Age * TurnsPerSecond * float.Tau;
            for (int i = 0; i <= Segments; i++)
            {
                float angle = from + float.Tau * Arc * i / Segments;
                arc[i] = centre + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            }

            canvas.DrawPolyline(visual.Value, arc, spinner.Colour, width);
            canvas.Anchor(visual.Value, null);
        }
    }
}
