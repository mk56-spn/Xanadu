using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Drawers.Playfields;

public static partial class PlayfieldRenderer
{
    /// <summary>How wide the spear is, playfield units.</summary>
    private const float SpearWidth = 12f;

    /// <summary>How far a bolt's zigzag swings off its straight line, playfield units.</summary>
    private const float BoltSwing = 22f;

    /// <summary>How many zigs a bolt takes from the body to where it lands.</summary>
    private const int BoltZigs = 7;

    /// <summary>How big the ring a pierce leaves at its tip grows, playfield units.</summary>
    private const float PierceRing = 46f;


    /// <summary>
    /// Every strike out this frame (<see cref="Thrust"/>): a spear from its butt
    /// <see cref="PlayRules.SpearBack"/> behind the body's centre out to its reach,
    /// shooting out fast and pulling back; a <see cref="Pierce"/>, a lance of
    /// light that flashes the whole way at once and rings at its tip; a
    /// <see cref="Bolt"/>, a zigzag that lands with a burst. Held strikes stay
    /// out. Stand-in looks for now.
    /// </summary>
    private static void DrawSpears(IRectCanvas canvas, Handle rid, EntityStore entities, PlayfieldView view, float alpha)
    {
        entities.Query<Thrust>().WithoutAnyTags(Tags.Get<Pierce, Bolt>()).Each(new DrawSpear(canvas, rid, view, alpha));
        entities.Query<Thrust>().AllTags(Tags.Get<Pierce>()).Each(new DrawPierce(canvas, rid, view, alpha));
        entities.Query<Thrust>().AllTags(Tags.Get<Bolt>()).Each(new DrawBolt(canvas, rid, view, alpha));
    }

    /// <summary>
    /// The ranger's three reaches round the body's centre on screen: a faint
    /// ring in each band's colour, so which ring a tap sits on reads before
    /// anything is struck.
    /// </summary>
    private static void DrawRangeGuide(IRectCanvas canvas, Handle rid, Vector2 center, float scale, float alpha)
    {
        foreach (var key in Xanadu.Model.Settings.KeybindActions.ActionKeys)
            canvas.DrawCircleOutline(rid, center, PlayRules.RangeReach(key) * scale, Faded(PlayfieldColors.RangeColor(key), alpha * 0.35f), 2f, 64);
    }

    private static Color Faded(Color color, float alpha) => new(color.R, color.G, color.B, color.A * alpha);

    /// <summary>How far through its life a strike is, 0 to 1.</summary>
    private static float Life(in Thrust thrust) => Math.Clamp(thrust.Age / Math.Max(0.01f, thrust.Lifetime), 0f, 1f);

    /// <summary>How strongly a flash strike shows: full while held, fading over its life otherwise.</summary>
    private static float Flash(in Thrust thrust) => thrust.EndMs >= 0 ? 1f : 1f - Life(thrust);

    /// <summary><paramref name="color"/> lifted toward white by <paramref name="share"/>, at <paramref name="alpha"/>.</summary>
    private static Color Lit(Color color, float share, float alpha) =>
        new(color.R + (1f - color.R) * share, color.G + (1f - color.G) * share, color.B + (1f - color.B) * share, color.A * alpha);

    private readonly struct DrawSpear(IRectCanvas canvas, Handle rid, PlayfieldView view, float alpha) : IEach<Thrust>
    {
        public void Execute(ref Thrust thrust)
        {
            float scale = view.Scale;
            Vector2 center = view.PlayfieldToScreen(thrust.From);
            float t = Life(thrust);
            float out_ = t < PlayRules.SpearOutShare ? t / PlayRules.SpearOutShare : 1f - (t - PlayRules.SpearOutShare) / (1f - PlayRules.SpearOutShare);
            if (out_ <= 0f)
                return;

            Vector2 tip = center + thrust.Way * (thrust.Reach * scale * out_);
            Vector2 butt = center - thrust.Way * (PlayRules.SpearBack * scale * out_);
            Vector2 side = new Vector2(-thrust.Way.Y, thrust.Way.X) * (SpearWidth * scale / 2f);
            Span<Vector2> corners = stackalloc Vector2[4];
            corners[0] = butt - side;
            corners[1] = tip - side;
            corners[2] = tip + side;
            corners[3] = butt + side;
            canvas.DrawPolygon(rid, corners, Faded(PlayfieldColors.ActionColor, alpha));
        }
    }

    private readonly struct DrawPierce(IRectCanvas canvas, Handle rid, PlayfieldView view, float alpha) : IEach<Thrust>
    {
        public void Execute(ref Thrust thrust)
        {
            float flash = Flash(thrust);
            if (flash <= 0f)
                return;

            float scale = view.Scale;
            Vector2 from = view.PlayfieldToScreen(thrust.From);
            Vector2 tip = from + thrust.Way * (thrust.Reach * scale);
            Vector2 side = new(-thrust.Way.Y, thrust.Way.X);
            Color color = PlayfieldColors.PierceColor;

            // A narrow wedge of light, widest at the body, a bright core down its middle.
            Span<Vector2> wedge = stackalloc Vector2[3];
            wedge[0] = from - side * (9f * scale);
            wedge[1] = tip;
            wedge[2] = from + side * (9f * scale);
            canvas.DrawPolygon(rid, wedge, Lit(color, 0.2f, alpha * flash * 0.55f));
            canvas.DrawLine(rid, from, tip, Lit(color, 0.7f, alpha * flash), 3f);

            // The tip: a diamond, and a ring that grows out from it as it fades.
            Span<Vector2> diamond = stackalloc Vector2[4];
            float d = 14f * scale;
            diamond[0] = tip + thrust.Way * d;
            diamond[1] = tip + side * d * 0.6f;
            diamond[2] = tip - thrust.Way * d;
            diamond[3] = tip - side * d * 0.6f;
            canvas.DrawPolygon(rid, diamond, Lit(color, 0.5f, alpha * flash));
            float ring = PierceRing * scale * (0.3f + 0.7f * Life(thrust));
            canvas.DrawCircleOutline(rid, tip, ring, Lit(color, 0.4f, alpha * flash), 2.5f, 24);
        }
    }

    private readonly struct DrawBolt(IRectCanvas canvas, Handle rid, PlayfieldView view, float alpha) : IEach<Thrust>
    {
        public void Execute(ref Thrust thrust)
        {
            float flash = Flash(thrust);
            if (flash <= 0f)
                return;

            float scale = view.Scale;
            Vector2 from = view.PlayfieldToScreen(thrust.From);
            Vector2 tip = from + thrust.Way * (thrust.Reach * scale);
            Vector2 side = new(-thrust.Way.Y, thrust.Way.X);
            Color color = PlayfieldColors.BoltColor;
            Color core = Lit(color, 0.75f, alpha * flash);
            Color glow = Lit(color, 0.2f, alpha * flash * 0.5f);

            // The zigzag: straight at both ends, swinging side to side between.
            Span<Vector2> points = stackalloc Vector2[BoltZigs + 1];
            for (int i = 0; i <= BoltZigs; i++)
            {
                float along = i / (float)BoltZigs;
                float swing = i == 0 || i == BoltZigs ? 0f : (i % 2 == 0 ? 1f : -1f) * BoltSwing * scale * (0.6f + 0.4f * MathF.Sin(i * 2.3f));
                points[i] = Vector2.Lerp(from, tip, along) + side * swing;
            }

            for (int i = 0; i < BoltZigs; i++)
            {
                canvas.DrawLine(rid, points[i], points[i + 1], glow, 9f);
                canvas.DrawLine(rid, points[i], points[i + 1], core, 3f);
            }

            // Where it lands: a burst and four short rays.
            canvas.DrawCircle(rid, tip, 20f * scale * (0.6f + 0.4f * flash), Lit(color, 0.5f, alpha * flash * 0.8f));
            for (int ray = 0; ray < 4; ray++)
            {
                float angle = MathF.PI / 4f + ray * MathF.PI / 2f;
                Vector2 way = new(MathF.Cos(angle), MathF.Sin(angle));
                canvas.DrawLine(rid, tip + way * (16f * scale), tip + way * (40f * scale), core, 2.5f);
            }
        }
    }
}
