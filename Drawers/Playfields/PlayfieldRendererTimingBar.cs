using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Systems.Canvas;
using static Xanadu.Model.Playfields.PlayfieldColors;

namespace Xanadu.Drawers.Playfields;

public static partial class PlayfieldRenderer
{
    /// <summary>
    /// The timing bar (<see cref="TimingBar"/>) along the top of what the view
    /// shows: a dark strip, the mark, and every note due soon scrolling in
    /// toward it, in muted colours: taps sage, dashes bigger in slate, orbs
    /// ochre; anything with a tail (an orb, a held tap) has a bar to it. A
    /// missed note greys out. The ranger's taps take their band's colour.
    /// </summary>
    private static void DrawTimingBar(IRectCanvas canvas, Handle rid, EntityStore entities, Rect2 visible, double nowMs, Fighter fighter)
    {
        Rect2 box = TimingBar.Box(visible);
        canvas.DrawRect(rid, box, TimingBarFill);
        canvas.DrawBorder(rid, box, BorderColor, 1f);
        var mark = new Vector2(box.Position.X + TimingBar.MarkX, box.Position.Y + box.Size.Y / 2f);
        canvas.DrawCircleOutline(rid, mark, TimingBar.DashRadius + 6f, TimingBarMark, 2f);
        entities.Query<Note>().EachEntity(new DrawBarNote(canvas, rid, entities, box, mark.Y, nowMs, fighter));
    }

    private readonly struct DrawBarNote(IRectCanvas canvas, Handle rid, EntityStore store, Rect2 box, float y, double nowMs, Fighter fighter) : IEachEntity<Note>
    {
        public void Execute(ref Note note, int id)
        {
            if (note.IsEntrance)
                return;

            long end = note.IsOrb ? note.EndMs : note.TimeMs;
            if (end < nowMs - TimingBar.PastMs || note.TimeMs > nowMs + TimingBar.LookaheadMs)
                return;

            bool missed = store.GetEntityById(id).Tags.Has<NoteMissed>();
            Color color = missed ? TimingBarMissed : note.IsDash ? TimingBarDash : note.IsOrb ? TimingBarOrb : ColorFor(note, fighter);
            float left = box.Position.X, right = box.End.X;
            float x = TimingBar.X(box, note.TimeMs, nowMs);
            if (note.HasTail)
            {
                float tail = Math.Min(TimingBar.X(box, note.EndMs, nowMs), right);
                float from = Math.Max(x, left);
                if (tail > from)
                    canvas.DrawRect(rid, new Rect2(from, y - TimingBar.HoldHeight / 2f, tail - from, TimingBar.HoldHeight), color);
            }

            float radius = note.IsDash ? TimingBar.DashRadius : TimingBar.TapRadius;
            if (x - radius < left || x + radius > right)
                return;

            canvas.DrawCircle(rid, new Vector2(x, y), radius, color);
            canvas.DrawCircleOutline(rid, new Vector2(x, y), radius, TimingBarEdge, 2f);
        }
    }
}
