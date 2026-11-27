using Friflo.Engine.ECS;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Drawers.Playfields;

public static partial class PlayfieldRenderer
{
    /// <summary>
    /// Every teleporter live at the playhead: two dormant red rifts
    /// (<see cref="Rifts.TeleporterLook"/>) breathing on the beat with motes
    /// drifting in, the exit fainter, and in the editor a faint line from the
    /// entry to the exit so the pair reads as one.
    /// </summary>
    private static void DrawTeleporters(IRectCanvas canvas, Handle rid, EntityStore entities, in PlayfieldItemFrame frame)
    {
        double now = frame.Playhead.ShownMs;
        double beat = frame.Playhead.Tempo.BeatAt(now);
        float since = (float)(beat - Math.Floor(beat));
        float pulse = (1f - since) * (1f - since);
        float halfHeight = Rifts.HalfHeight, bodyHalf = Rifts.BodyHalf;
        double tripMs = Model.Levels.TempoMap.BeatMs(frame.Playhead.Tempo.At(now).Bpm) * 2d;
        float open = bodyHalf * 0.35f * (1f + 0.35f * pulse);

        Xif look = Rifts.TeleporterLook;
        Rifts.Set(look, "rift_release", 0f);
        Rifts.Set(look, "rift_glow", bodyHalf * 3.5f, halfHeight * 1.5f, 0.35f + 0.12f * pulse);
        Rifts.Set(look, "rift_motes", (float)((now / tripMs) % 1d), halfHeight * 2.6f, 0.6f, 1f);
        Rifts.Set(look, "rift_ring", halfHeight * (0.7f + 2.6f * pulse), 2f + 2f * since, 0f);
        Rifts.Set(look, "rift_lens", open * 2.2f, open, 0.45f + 0.3f * pulse, 0.85f + 0.15f * pulse);
        Rifts.Set(look, "rift_pips", 0f, 0f, 22f, 6f);
        Rifts.Set(look, "rift_exit", 0f, 0f, 0f, 0f);
        entities.Query<Teleporter>().Each(new DrawTeleporter(canvas, rid, frame.View, frame.Editor, now));
    }

    private readonly struct DrawTeleporter(IRectCanvas canvas, Handle rid, PlayfieldView view, bool editor, double now) : IEach<Teleporter>
    {
        public void Execute(ref Teleporter teleporter)
        {
            if (!editor && !teleporter.LiveAt(now))
                return;

            Vector2 entry = view.PlayfieldToScreen(teleporter.Entry);
            Vector2 exit = view.PlayfieldToScreen(teleporter.Exit);
            if (editor)
                canvas.DrawLine(rid, entry, exit, PlayfieldColors.TeleporterColor with { A = 0.35f }, 2f);
            Draw(entry, XifTint.Plain);
            Draw(exit, XifTint.Faded(0.55f));
        }

        private void Draw(Vector2 centre, XifTint tint)
        {
            var placement = new Transform2D(new Vector2(view.Scale, 0f), new Vector2(0f, view.Scale), centre);
            XifDrawer.Shared.DrawNode(canvas, rid, Rifts.TeleporterLook, placement, view.Scale, tint);
        }
    }
}
