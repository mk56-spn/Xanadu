using Xanadu.Core.Theme;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Timeline;

namespace Xanadu.Drawers.Animator;

/// <summary>Draws each override as a bar across its time on its bone's override row, with grips to drag at its ends.</summary>
public static class AnimatorOverrideBars
{
    private const float Inset = 2f;
    private const float GripWidth = 4f;
    private const int FontSize = 11;

    /// <summary>The narrowest a bar is drawn, so even a very short override shows and can be grabbed.</summary>
    private const float MinWidth = GripWidth * 2 + 4f;

    public static void Draw(IRectCanvas canvas, Handle target, TimelinePainter painter, AnimatorTimelineModel model, RigLimbTarget? selected)
    {
        for (int screenRow = 0; screenRow < model.LastRow - model.FirstRow; screenRow++)
        {
            AnimatorTrackRow track = model.Tracks[model.FirstRow + screenRow];
            if (!track.IsOverride)
                continue;

            Rect2 row = model.RowRect(screenRow);
            foreach (RigLimbTarget item in model.Clip.Targets)
            {
                if (item.BoneId == track.Id)
                    DrawBar(canvas, target, painter, model, row, item, ReferenceEquals(item, selected));
            }
        }
    }

    private static void DrawBar(
        IRectCanvas canvas,
        Handle target,
        TimelinePainter painter,
        AnimatorTimelineModel model,
        Rect2 row,
        RigLimbTarget item,
        bool selected)
    {
        float left = model.XForSeconds(item.From);
        float right = model.XForSeconds(item.To);
        if (right - left < MinWidth)
        {
            float middle = (left + right) / 2;
            left = middle - MinWidth / 2;
            right = middle + MinWidth / 2;
        }

        left = Math.Max(left, model.Ruler.Position.X);
        right = Math.Min(right, model.Ruler.End.X);
        if (right <= left)
            return;

        Color color = item.Shape == RigTargetShape.Spot ? Palette.Lime : Palette.Violet;
        var bar = new Rect2(left, row.Position.Y + Inset, right - left, row.Size.Y - Inset * 2);
        double from = item.From * 1000.0, to = item.To * 1000.0;
        painter.Held(from, to, bar.Position.Y, bar.End.Y, new Color(color, selected ? 0.55f : 0.3f), MinWidth);
        painter.Held(from, to, bar.Position.Y, bar.End.Y, color, MinWidth, GripWidth);
        painter.Held(from, to, bar.Position.Y, bar.End.Y, color, MinWidth, GripWidth, end: true);
        if (bar.Size.X > GripWidth * 2 + 40f)
        {
            canvas.DrawTextStyledLeft(
                target,
                new Rect2(bar.Position.X + GripWidth + 4f, row.Position.Y + 2f, bar.Size.X - GripWidth * 2 - 8f, row.Size.Y - 4f),
                $"{AnimatorTargetLabels.Name(item)}  {item.To - item.From:0.00}s",
                Palette.Text,
                FontSize);
        }
    }
}
