using Xanadu.Core.Timeline;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Timeline;
using Color = Xanadu.Core.Maths.Color;
using Rect2 = Xanadu.Core.Maths.Rect2;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// One shader clip on the clip timeline (<see cref="ClipTimeline"/>), as marks on its GPU stack: its band at each turn
/// of its loop in the window, following the clip's own curve, its staggered copies fading behind it, and its keys.
/// </summary>
internal static class ClipBands
{
    /// <summary>Copies of a staggered clip drawn after the first.</summary>
    public const int StaggerCopies = 4;

    /// <summary>Seconds in one of a clip's units: a beat at the lab's tempo, or a second.</summary>
    public static double Unit(SlangClip clip) => clip.Beats ? 60 / ClipTimeline.LabBpm : 1;

    /// <summary>One clip's band on its row: at each turn of its loop in the window, then its staggered copies fading.</summary>
    /// <param name="originMs">Where its clock reads 0 on the timeline: 0, or a key's press.</param>
    public static void Draw(TimelinePainter painter, TimelineAxis axis, Rect2 row, SlangClip clip, Color colour, double originMs)
    {
        double unit = Unit(clip) * 1000;
        double period = clip.Loop > 0 && double.IsFinite(clip.Loop) ? clip.Loop * unit : 0;
        double reach = (clip.Span + clip.StaggerStep * CopiesOf(clip)) * unit;
        int firstTurn = period > 0 ? (int)Math.Floor((axis.StartMs - originMs - clip.Start * unit - reach) / period) : 0;
        int lastTurn = period > 0 ? (int)Math.Ceiling((axis.EndMs - originMs) / period) : 0;
        // A key's clock starts at its press: nothing before it.
        if (clip.OnKey)
            firstTurn = Math.Max(0, firstTurn);
        Rect2 band = new(row.Position.X, row.Position.Y + 2, row.Size.X, row.Size.Y - 4);
        uint curve = painter.Curve(clip.ProgressAt);
        for (int copy = CopiesOf(clip); copy >= 0; copy--)
        {
            Color shade = colour with { A = copy == 0 ? 0.85f : 0.45f / copy };
            double shift = copy * clip.StaggerStep * unit;
            for (int turn = firstTurn; turn <= lastTurn; turn++)
            {
                double from = originMs + clip.Start * unit + shift + turn * period;
                double to = from + clip.Span * unit;
                painter.Span(band, from, to, curve, shade);
                if (copy != 0)
                    continue;

                // Its start, and each key where the clip's progress reaches it.
                painter.Line(from, band.Position.Y, band.End.Y, colour, 2, clamped: true);
                foreach (double key in clip.Keys)
                {
                    double at = from + clip.KeyFraction(key) * clip.Length * unit;
                    painter.Key(band, at, 4, UiRole.TextBright, EasePreset.Linear);
                }
            }
        }
    }

    private static int CopiesOf(SlangClip clip) => clip.StaggerStep > 0 ? StaggerCopies : 0;
}
