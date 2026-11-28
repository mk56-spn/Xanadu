using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Timeline;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Timeline;

/// <summary>
/// Presses and drags on every timeline, read the same way in every tool: the
/// time scrollbar, the row scrollbar and the wheel over the rows, fixed handles (event flags, loop
/// ends), scrubbing the ruler, track labels, items on the rows, and a box over
/// empty row space. The tool describes its timeline as a
/// <see cref="TimelineScene"/> in its <see cref="TimelineFrame"/> and is told what
/// each gesture meant through the timeline signals; it never sees the pointer.
/// </summary>
public sealed class TimelineInputSystem(IPointerInputSource pointer, IWheelSource wheel)
    : QuerySystem<TimelineFrame, TimelineView>
{
    /// <summary>How far a Shift-press on a selected item may move and still count as a click that takes it out.</summary>
    public const float ClickSlop = 3f;

    protected override void OnUpdate()
    {
        foreach (Entity entity in Query.ToEntityList())
            Update(entity, new Owner(entity));
    }

    private void Update(Entity entity, Owner input)
    {
        TimelineFrame frame = entity.GetComponent<TimelineFrame>();
        TimelineGesture gesture = frame.Gesture;
        TimelineScene? scene = frame.Blocked ? null : frame.Scene;
        PointerInput press = pointer.Read();
        if (scene is null || !entity.TryGetComponent(out TimelineLayer layer))
        {
            if (gesture.Active)
                End(entity, input, gesture, press.Position);
            gesture.SurfaceHeld = false;
            gesture.Waiting = false;
            return;
        }

        TimelineStack stack = layer.Stack;
        TimelineAnswer? answer = stack.Answer;
        bool pressed = scene.Surface.IsNull ? press.Pressed : scene.Surface.Tags.Has<Pressed>();
        if (pressed && !gesture.SurfaceHeld)
        {
            // The press waits for the GPU's answer about where it went down.
            gesture.Waiting = true;
            gesture.PressedAt = press.Position;
            gesture.PressedShift = press.Shift;
        }

        gesture.SurfaceHeld = pressed;
        if (wheel.Notches != 0 && scene.Lanes is { } wheeled && answer is { } over && over.In(TimelineAnswer.Panel))
        {
            // Zooming is the wheel system's; what reaches here scrolls the rows.
            input.ScrollRows(wheeled.Clamp(wheeled.First - Math.Sign(wheel.TakeWheel())));

            // A box being dragged has to see the scroll this frame.
            scene = input.Scene() ?? scene;
        }

        Settle(input, gesture, answer);
        if (gesture.Waiting && answer is { } about && about.Tested == gesture.PressedAt)
        {
            gesture.Waiting = false;
            if (about.In(TimelineAnswer.Panel))
                Begin(entity, input, gesture, scene, about, press with { Position = gesture.PressedAt, Shift = gesture.PressedShift });
        }
        else if (gesture.Active && !press.Pressed)
            End(entity, input, gesture, press.Position);
        else if (gesture.Active)
            Drag(entity, input, gesture, scene, press, answer);

        // What the stack is asked about this frame: a press until it answers, else the pointer; the box being dragged,
        // or the one let go until its selection is in.
        Rect2 box = gesture.Box.Active ? gesture.Box.Bounds : gesture.Settling ?? default;
        stack.Ask(scene, gesture.Waiting ? gesture.PressedAt : press.Position, box);
    }

    private static void Begin(Entity entity, Owner input, TimelineGesture gesture, TimelineScene scene, TimelineAnswer answer, PointerInput press)
    {
        Vector2 point = press.Position;
        gesture.Clear();
        gesture.StartPointer = point;

        if (scene.TimeBar is { } timeBar && answer.In(TimelineAnswer.TimeBar))
        {
            Start(input, gesture, TimelineGestureKind.TimeScroll);
            gesture.ScrollGrab = timeBar.Slider(scene.Axis, scene.DurationMs)
                .Grab(point.X, TimelineTimeBar.Value(scene.Axis, scene.DurationMs));
            ScrollTime(entity, scene, timeBar, point.X, gesture.ScrollGrab);
            return;
        }

        if (scene.Lanes is { HasBar: true } barred && answer.In(TimelineAnswer.RowBar))
        {
            Start(input, gesture, TimelineGestureKind.RowScroll);
            gesture.ScrollGrab = barred.Slider.Grab(point.Y, barred.Value);
            input.ScrollRows(barred.FirstFor(barred.Slider.ValueAt(point.Y, gesture.ScrollGrab)));
            return;
        }

        if (Current(scene, answer.Fixed) is { } handle)
        {
            Take(entity, input, gesture, scene, handle.Item, handle.Part, press.Shift);
            return;
        }

        if (answer.In(TimelineAnswer.Scrub) && !(press.Shift && scene.ShiftBoxesOnScrub))
        {
            Hold(entity, scene);
            Start(input, gesture, TimelineGestureKind.Scrub);
            Scrub(input, scene, point.X, press.Shift);
            return;
        }

        if (scene.Lanes is not { } lanes || answer.Lane < 0)
            return;

        if (!answer.In(TimelineAnswer.Body))
        {
            input.LabelPressed(answer.Lane, point);
            return;
        }

        if (Current(scene, answer.OnLane) is { } onLane)
        {
            Take(entity, input, gesture, scene, onLane.Item, onLane.Part, press.Shift);
            return;
        }

        // Empty row space: the owner reacts to the press, and dragging on draws a box.
        List<object> existing = TimelineGesture.Selected(scene);
        Hold(entity, scene);
        Start(input, gesture, TimelineGestureKind.Box);
        input.LanePressed(answer.Lane, scene.SnappedAt(point.X, press.Shift), press.Shift);
        Vector2 content = lanes.ToContent(point);
        if (press.Shift)
            gesture.Box.Begin(content, additive: true, existing);
        else
            gesture.Box.Arm(content);
    }

    /// <summary>The item the GPU named, as the owner describes it now (it named it as it was a few frames ago); null when it has gone.</summary>
    private static (TimelineItem Item, TimelineGrabPart Part)? Current(TimelineScene scene, (TimelineItem Item, TimelineGrabPart Part)? named)
    {
        if (named is not { } picked)
            return null;
        foreach (TimelineItem item in scene.Items)
        {
            if (Equals(item.Ref, picked.Item.Ref))
                return (item, picked.Part);
        }

        return null;
    }

    /// <summary>A box let go: once the GPU has answered about it, it becomes the selection.</summary>
    private static void Settle(Owner input, TimelineGesture gesture, TimelineAnswer? answer)
    {
        if (gesture.Settling is not { } box || answer is null || answer.Box != box)
            return;
        gesture.Settling = null;
        input.BoxSelected(Joined(gesture.SettlingBasis, answer.Covered));
    }

    private static List<object> Joined(List<object> basis, List<object> hits)
    {
        var selection = new List<object>(basis);
        foreach (object hit in hits)
            if (!selection.Contains(hit))
                selection.Add(hit);
        return selection;
    }

    private static void Take(
        Entity entity,
        Owner input,
        TimelineGesture gesture,
        TimelineScene scene,
        TimelineItem item,
        TimelineGrabPart part,
        bool shift)
    {
        TimelinePick pick = item.Role != TimelineItemRole.Selectable ? TimelinePick.None
            : shift ? item.Selected ? TimelinePick.RemoveOnClick : TimelinePick.Add
            : item.Selected ? TimelinePick.Lead : TimelinePick.Only;

        gesture.Item = item;
        gesture.Part = part;
        gesture.PendingRemove = pick == TimelinePick.RemoveOnClick;
        Hold(entity, scene);
        Start(input, gesture, TimelineGestureKind.Item);
        input.ItemPressed(item, pick, part);
    }

    private static void Start(Owner input, TimelineGesture gesture, TimelineGestureKind kind)
    {
        gesture.Kind = kind;
        input.GestureStarted(kind);
    }

    private void Drag(Entity entity, Owner input, TimelineGesture gesture, TimelineScene scene, PointerInput press, TimelineAnswer? answer)
    {
        Vector2 point = press.Position;
        switch (gesture.Kind)
        {
            case TimelineGestureKind.RowScroll when scene.Lanes is { } lanes:
                input.ScrollRows(lanes.FirstFor(lanes.Slider.ValueAt(point.Y, gesture.ScrollGrab)));
                return;

            case TimelineGestureKind.TimeScroll when scene.TimeBar is { } timeBar:
                ScrollTime(entity, scene, timeBar, point.X, gesture.ScrollGrab);
                return;

            case TimelineGestureKind.Box when scene.Lanes is { } lanes:
                if (!gesture.Box.Update(lanes.ToContent(point), out _))
                    return;
                Publish(entity, gesture);
                // What the GPU found under a box a few frames ago, while it is dragged; the box let go settles exactly.
                if (answer is not null && answer != gesture.Answered && answer.Box.Size != Vector2.Zero)
                {
                    gesture.Answered = answer;
                    input.BoxSelected(gesture.Box.Selection(answer.Covered));
                }
                return;

            case TimelineGestureKind.Scrub:
                // Out past the middle of the ruler the held window pans, and the scrub reads the panned window.
                if (TimelineScrub.Pan(
                        ref entity.GetComponent<TimelineView>(),
                        scene.Axis.Area,
                        point.X,
                        Tick.deltaTime,
                        (long)Math.Round(scene.DurationMs)))
                {
                    scene = input.Scene() ?? scene;
                }

                Scrub(input, scene, point.X, press.Shift);
                return;

            case TimelineGestureKind.Item:
                MoveItem(input, gesture, scene, press);
                return;
        }
    }

    /// <summary>
    /// Pins the visible window where the time scrollbar's thumb is dragged to;
    /// the playhead stays where it is, and the pin lets go when it moves out.
    /// </summary>
    private static void ScrollTime(Entity entity, TimelineScene scene, TimelineTimeBar bar, float x, float grab)
    {
        float value = bar.Slider(scene.Axis, scene.DurationMs).ValueAt(x, grab);
        ref TimelineView view = ref entity.GetComponent<TimelineView>();
        view.PinStartMs = TimelineTimeBar.StartFor(scene.Axis, scene.DurationMs, value);
        view.PinNowMs = (long)Math.Round(entity.GetComponent<TimelineFrame>().NowMs);
        view.Pinned = true;
    }

    /// <summary>Sends the playhead to the time under the pointer, kept on the axis when the pointer runs off it.</summary>
    private static void Scrub(Owner input, TimelineScene scene, float x, bool free) =>
        input.Scrub(scene.ScrubAt(Math.Clamp(x, scene.Axis.Left, scene.Axis.Right), free));

    /// <summary>Retimes the taken item once the press has moved past its slop.</summary>
    private static void MoveItem(Owner input, TimelineGesture gesture, TimelineScene scene, PointerInput press)
    {
        Vector2 point = press.Position;
        TimelineItem item = gesture.Item;
        if (!gesture.Moving)
        {
            if (item.Slop > 0 && point.DistanceTo(gesture.StartPointer) < item.Slop)
                return;
            gesture.Moving = true;
        }

        if (item.Shape == TimelineItemShape.Marker)
        {
            // Moved by as much time as the pointer, so where it was grabbed stays under the pointer.
            double moved = item.FromMs + scene.TimeAt(point.X) - scene.TimeAt(gesture.StartPointer.X);
            double ms = press.Shift ? moved : scene.Snap(moved);
            input.ItemMoved(item, ms, ms);
            return;
        }

        var span = new TimelineSpanDrag(gesture.Part, item.FromMs, item.ToMs, scene.TimeAt(gesture.StartPointer.X));
        (double from, double to) = span.Apply(
            scene.TimeAt(point.X),
            press.Shift ? ms => ms : scene.Snap,
            item.LowMs,
            item.HighMs,
            item.MinLengthMs);
        input.ItemMoved(item, from, to);
    }

    private static void End(Entity entity, Owner input, TimelineGesture gesture, Vector2 point)
    {
        TimelineGestureKind kind = gesture.Kind;
        if (kind == TimelineGestureKind.Item)
            input.ItemReleased(gesture.Item, gesture.PendingRemove && point.DistanceTo(gesture.StartPointer) < ClickSlop);

        if (kind == TimelineGestureKind.Box)
        {
            if (gesture.Box.Active)
            {
                gesture.Settling = gesture.Box.Bounds;
                gesture.SettlingBasis = gesture.Box.Selection([]);
            }

            gesture.Box.End();
            Publish(entity, gesture);
        }

        TimelineScrub.Release(ref entity.GetComponent<TimelineView>());
        gesture.Clear();
        input.GestureEnded(kind);
    }

    /// <summary>Keeps the visible window still while the gesture moves the playhead or an item.</summary>
    private static void Hold(Entity entity, TimelineScene scene) =>
        TimelineScrub.Hold(
            ref entity.GetComponent<TimelineView>(),
            new TimeWindow((long)Math.Round(scene.Axis.StartMs), (long)Math.Round(scene.Axis.EndMs)));

    private static void Publish(Entity entity, TimelineGesture gesture)
    {
        if (entity.HasComponent<UiMarqueeBox>())
            gesture.Box.Publish(ref entity.GetComponent<UiMarqueeBox>());
    }

    /// <summary>The owner of one timeline, reached through signals on its entity.</summary>
    private readonly record struct Owner(Entity Timeline)
    {
        /// <summary>Has the owner describe the timeline again (after a scroll or pan) and reads it.</summary>
        public TimelineScene? Scene() => TimelineFrame.Refresh(Timeline).Scene;

        public void GestureStarted(TimelineGestureKind kind) => Timeline.EmitSignal(new TimelineGestureStarted(kind));
        public void GestureEnded(TimelineGestureKind kind) => Timeline.EmitSignal(new TimelineGestureEnded(kind));
        public void ScrollRows(int first) => Timeline.EmitSignal(new TimelineRowsScrolled(first));
        public void Scrub(double ms) => Timeline.EmitSignal(new TimelineScrubbed(ms));
        public void LabelPressed(int lane, Vector2 point) => Timeline.EmitSignal(new TimelineLabelPressed(lane, point));
        public void LanePressed(int lane, double ms, bool additive) => Timeline.EmitSignal(new TimelineLanePressed(lane, ms, additive));
        public void ItemPressed(in TimelineItem item, TimelinePick pick, TimelineGrabPart part) => Timeline.EmitSignal(new TimelineItemPressed(item, pick, part));
        public void ItemMoved(in TimelineItem item, double fromMs, double toMs) => Timeline.EmitSignal(new TimelineItemMoved(item, fromMs, toMs));
        public void ItemReleased(in TimelineItem item, bool remove) => Timeline.EmitSignal(new TimelineItemReleased(item, remove));
        public void BoxSelected(IReadOnlyList<object> selection) => Timeline.EmitSignal(new TimelineBoxSelected(selection));
    }
}
