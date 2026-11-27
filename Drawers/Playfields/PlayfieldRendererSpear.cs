using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Drawers.Playfields;

public static partial class PlayfieldRenderer
{
    /// <summary>How wide the spear is, playfield units.</summary>
    private const float SpearWidth = 12f;

    /// <summary>The share of a poke spent shooting out to full reach; the rest pulls it back.</summary>
    private const float SpearOutShare = 0.3f;

    /// <summary>
    /// Every spear poking out this frame (<see cref="Thrust"/>): a box from the
    /// body's centre out along its way to <see cref="PlayRules.SpearReach"/>,
    /// shooting out fast and pulling back. A stand-in look for now.
    /// </summary>
    private static void DrawSpears(IRectCanvas canvas, Handle rid, EntityStore entities, Vector2 center, float scale, float alpha) =>
        entities.Query<Thrust>().Each(new DrawSpear(canvas, rid, center, scale, alpha));

    private readonly struct DrawSpear(IRectCanvas canvas, Handle rid, Vector2 center, float scale, float alpha) : IEach<Thrust>
    {
        public void Execute(ref Thrust thrust)
        {
            float t = Math.Clamp(thrust.Age / Math.Max(0.01f, thrust.Lifetime), 0f, 1f);
            float out_ = t < SpearOutShare ? t / SpearOutShare : 1f - (t - SpearOutShare) / (1f - SpearOutShare);
            float length = PlayRules.SpearReach * scale * out_;
            if (length < 0.5f)
                return;

            Vector2 along = thrust.Way * length;
            Vector2 side = new Vector2(-thrust.Way.Y, thrust.Way.X) * (SpearWidth * scale / 2f);
            Span<Vector2> corners = stackalloc Vector2[4];
            corners[0] = center - side;
            corners[1] = center + along - side;
            corners[2] = center + along + side;
            corners[3] = center + side;
            Color color = PlayfieldColors.ActionColor;
            canvas.DrawPolygon(rid, corners, new Color(color.R, color.G, color.B, color.A * alpha));
        }
    }
}
