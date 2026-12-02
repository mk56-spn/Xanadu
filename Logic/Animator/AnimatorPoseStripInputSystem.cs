using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Logic.Animator.Commands;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Logic.Animator;

// Reads the pointer over the Pose Strip canvas, the same way AnimatorTimelineInputSystem does.
#pragma warning disable RS0030

/// <summary>
/// Pointer and wheel input for the Framed Mode Visual Pose Strip:
/// click a card to select it, drag a card horizontally to reorder, drag a card's
/// right edge (or scroll over a card) to adjust its hold duration, Shift+scroll to pan.
/// </summary>
public sealed class AnimatorPoseStripInputSystem(IPointerInputSource pointer, IWheelSource? wheel = null)
    : QuerySystem<AnimatorDocument, AnimatorUi, AnimatorFramedState>
{
    private const float ReorderThreshold = 8f;
    private const float PixelsPerHoldFrame = 18f;
    private bool _wasPressed;

    protected override void OnUpdate()
    {
        PointerInput input = pointer.Read();
        bool begin = input.Pressed && !_wasPressed;
        bool end = !input.Pressed && _wasPressed;
        _wasPressed = input.Pressed;

        foreach (Entity session in Query.ToEntityList())
            Update(session, input, wheel, begin, end);
    }

    private static void Update(Entity session, PointerInput input, IWheelSource? wheel, bool begin, bool end)
    {
        AnimatorUi ui = session.GetComponent<AnimatorUi>();
        ref AnimatorFramedState framed = ref session.GetComponent<AnimatorFramedState>();
        if (ui.Framed.PoseStrip.IsNull || !ui.Framed.PoseStrip.Enabled)
        {
            framed.DragKind = PoseStripDragKind.None;
            framed.HoverCard = -1;
            framed.HoverEdgeCard = -1;
            return;
        }

        Rect2 area = AnimatorGeometry.PanelArea(ui.Framed.PoseStrip);
        AnimatorDocument doc = session.GetComponent<AnimatorDocument>();
        RigClip? clip = AnimatorSession.CurrentClip(doc);
        List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, framed.Fps);

        bool overStrip = area.HasPoint(input.Position) &&
                         input.Position.Y >= area.Position.Y + AnimatorPoseStripLayout.StripPadding + AnimatorPoseStripLayout.HeaderHeight;

        if (overStrip)
        {
            (int hit, bool onEdge) = AnimatorPoseStripLayout.HitTest(area, cards.Count, framed.ScrollX, input.Position);
            framed.HoverCard = hit;
            framed.HoverEdgeCard = onEdge ? hit : -1;

            int notches = wheel is { Notches: not 0 } ? wheel.TakeWheel() : 0;
            if (notches != 0)
            {
                if (input.Shift || hit < 0)
                {
                    float maxScroll = MathF.Max(0f,
                        cards.Count * (AnimatorPoseStripLayout.CardWidth + AnimatorPoseStripLayout.CardGap) - area.Size.X + 40f);
                    framed.ScrollX = Math.Clamp(framed.ScrollX - notches * 48f, 0f, maxScroll);
                }
                else
                {
                    AnimatorFramedCommands.StepPoseHold(session, hit, notches > 0 ? 1 : -1);
                }
            }

            if (begin && hit >= 0)
            {
                AnimatorFramedCommands.SelectPoseCard(session, hit);
                framed.DragCard = hit;
                framed.DragStartX = input.Position.X;
                framed.DragStartHold = cards[hit].HoldFrames;
                framed.DropIndex = hit;
                if (onEdge)
                {
                    AnimatorHistoryCommands.BeginGesture(session);
                    framed.DragKind = PoseStripDragKind.HoldEdge;
                }
                else
                {
                    framed.DragKind = PoseStripDragKind.Reorder;
                }
            }
        }
        else
        {
            framed.HoverCard = -1;
            framed.HoverEdgeCard = -1;
        }

        if (framed.DragKind == PoseStripDragKind.HoldEdge)
        {
            if (input.Pressed)
            {
                int delta = (int)MathF.Round((input.Position.X - framed.DragStartX) / PixelsPerHoldFrame);
                AnimatorFramedCommands.SetPoseHold(session, framed.DragCard, framed.DragStartHold + delta);
            }
            if (end)
            {
                AnimatorHistoryCommands.EndGesture(session, null);
                framed.DragKind = PoseStripDragKind.None;
                framed.DragCard = -1;
            }
        }
        else if (framed.DragKind == PoseStripDragKind.Reorder)
        {
            if (input.Pressed)
            {
                if (MathF.Abs(input.Position.X - framed.DragStartX) >= ReorderThreshold)
                    framed.DropIndex = AnimatorPoseStripLayout.DropIndexAt(area, cards.Count, framed.ScrollX, input.Position.X);
            }
            if (end)
            {
                int from = framed.DragCard;
                int to = framed.DropIndex;
                framed.DragKind = PoseStripDragKind.None;
                framed.DragCard = -1;
                framed.DropIndex = -1;
                if (from >= 0 && to >= 0 && from != to)
                    AnimatorFramedCommands.ReorderPoseCard(session, from, to);
            }
        }
    }
}
