using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Drawers.Playfields;

public static partial class PlayfieldRenderer
{
    /// <summary>How wide the spear is, playfield units.</summary>
    private const float SpearWidth = 12f;

    /// <summary>
    /// Every spear poking out this frame (<see cref="Thrust"/>): a box from the
    /// butt <see cref="PlayRules.SpearBack"/> behind the body's centre where it
    /// poked, out along its way to <see cref="PlayRules.SpearReach"/>,
    /// shooting out fast and pulling back, or staying out while a held poke is
    /// open. A stand-in look for now.
    /// </summary>
    private static void DrawSpears(IRectCanvas canvas, Handle rid, EntityStore entities, PlayfieldView view, float alpha) =>
        entities.Query<Thrust>().Each(new DrawSpear(canvas, rid, view, alpha));

    private readonly struct DrawSpear(IRectCanvas canvas, Handle rid, PlayfieldView view, float alpha) : IEach<Thrust>
    {
        public void Execute(ref Thrust thrust)
        {
            float scale = view.Scale;
            Vector2 center = view.PlayfieldToScreen(thrust.From);
            float t = Math.Clamp(thrust.Age / Math.Max(0.01f, thrust.Lifetime), 0f, 1f);
            float out_ = t < PlayRules.SpearOutShare ? t / PlayRules.SpearOutShare : 1f - (t - PlayRules.SpearOutShare) / (1f - PlayRules.SpearOutShare);
            if (out_ <= 0f)
                return;

            Vector2 tip = center + thrust.Way * (PlayRules.SpearReach * scale * out_);
            Vector2 butt = center - thrust.Way * (PlayRules.SpearBack * scale * out_);
            Vector2 side = new Vector2(-thrust.Way.Y, thrust.Way.X) * (SpearWidth * scale / 2f);
            Span<Vector2> corners = stackalloc Vector2[4];
            corners[0] = butt - side;
            corners[1] = tip - side;
            corners[2] = tip + side;
            corners[3] = butt + side;
            Color color = PlayfieldColors.ActionColor;
            canvas.DrawPolygon(rid, corners, new Color(color.R, color.G, color.B, color.A * alpha));
        }
    }
}
