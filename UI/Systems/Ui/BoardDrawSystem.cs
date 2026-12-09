using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Draws every <see cref="UiBoard"/> into a canvas item of its own under its node,
/// clipped to the node's box: a dot grid (a shader, <see cref="GridShader"/>, worked out per pixel), frames behind the boxes they hold
/// (titled top-left), the lines between boxes (with an arrowhead on an <see cref="Arrowheads"/> board; over frames, under
/// boxes, bent round the boxes in their way), boxes with their text wrapped and
/// centred (or, with a kind or value, a header of text and kind over a value box),
/// the selection, the link dot and resize corner under the pointer, a line being dragged, and the caret while a box is typed into. Colours
/// are the theme's roles and categories. Drawn again whole only when something it shows changed
/// (<see cref="BoardLook"/>), or every frame while a gesture or typing is under way. A board with an
/// <see cref="BoardState.Underlay"/> draws it over its box between its backing and its
/// boxes, and leaves its lines to it, drawing only their arrowheads (if any).
/// </summary>
public sealed class BoardDrawSystem(IRectCanvas canvas) : QuerySystem<UiBoard>
{
    private const string GridShader = "Assets/Shaders/Ui/board_grid";
    private const float GridStep = 50, MinGridGap = 24, Pad = 14, LineWidth = 3, LineGap = 1.3f, MinFont = 7, FadeStep = 16;

    /// <summary>A line's bridge over another, in pixels: its radius, the half circle's steps, and how far (in radii) from a segment's ends a crossing must be to get one.</summary>
    private const float HopRadius = 6, HopClear = 1.5f;
    private const int HopSteps = 8;

    private readonly List<string> _lines = [];
    private readonly List<BoardBox> _boxes = [];

    protected override void OnUpdate()
    {
        foreach (Entity entity in Query.ToEntityList())
        {
            ref UiBoard ui = ref entity.GetComponent<UiBoard>();
            Draw(entity, ui.Board, ui.State);
        }
    }

    private void Draw(Entity entity, Board board, BoardState state)
    {
        if (!state.HasItem)
        {
            // Children draw in the order they were made: the backing, the underlay, then the lines and boxes, in one
            // container over the board's box that clips them.
            UiNode layers = UiNode.Wrap(entity).Column().IgnoreLayout().Clip();
            layers.Rect(Colors.White).IgnoreLayout().Tag<BoardBacking>();
            layers.Rect(Colors.White).IgnoreLayout().Tag<BoardUnderlay>().Hidden();
            state.Item = Made(layers.Rect(Colors.Transparent).IgnoreLayout().Tag<BoardContent>().Entity);
            state.HasItem = true;
        }

        UiThemeRoles roles = UiThemes.Of(entity);
        int look = BoardLook.Of(entity, board, state, roles);
        if (look == state.Drawn && state.Gesture == BoardGestureKind.None && state.Editing == 0)
            return;
        state.Drawn = look;

        Handle item = state.Item;
        Rect2 area = new(state.Local(state.Area.Position), state.Area.Size);
        CanvasServer.Current.SetCustomRect(item, true, area);
        canvas.Clear(item);
        foreach (Entity layers in entity.ChildEntities)
            Layers(UiNode.Wrap(layers).Size(state.Area.Size), state, roles);

        _boxes.Clear();
        foreach (BoardBox box in board.PaintOrder())
        {
            if (board.IsFrame(box))
                Box(item, state, box, true);
            else
                _boxes.Add(box);
        }

        List<List<Vector2>?> paths = board.Paths();
        bool heads = entity.Tags.Has<Arrowheads>();
        // Each line hops over the lines drawn before it where they cross.
        List<List<LineHop>> hops = LineHops.Of(paths, HopRadius * HopClear / state.Zoom);
        for (int i = 0; i < paths.Count; i++)
        {
            if (paths[i] is { } path)
                Link(item, board, state, board.Links[i], path, hops[i], heads);
        }

        foreach (BoardBox box in _boxes)
            Box(item, state, box, false);
        if (!entity.Tags.Has<ReadOnly>())
            Handles(item, board, state);
    }

    /// <summary>The board's layers sized to its box: the backing with its material, the underlay shown with its own.</summary>
    private static void Layers(UiNode layers, BoardState state, UiThemeRoles roles)
    {
        foreach (Entity child in layers.Entity.ChildEntities)
        {
            UiNode part = UiNode.Wrap(child).Size(state.Area.Size);
            if (child.Tags.Has<BoardBacking>())
                part.With(new UiMaterial(Backing(state, roles)));
            else if (child.Tags.Has<BoardUnderlay>() && state.Underlay is { } underlay)
                part.Hidden(false).With(new UiMaterial(underlay));
            else if (child.Tags.Has<BoardUnderlay>())
                part.Hidden(true);
        }
    }

    /// <summary>A canvas item of the board's, under its node's, clipped.</summary>
    private static Handle Made(Entity entity)
    {
        Handle item = CanvasServer.Current.CreateItem();
        if (entity.TryGetComponent(out VisualItem visual))
            CanvasServer.Current.SetParent(item, visual.Value);
        CanvasServer.Current.SetClip(item, true);
        return item;
    }

    /// <summary>The backing's material: its colour and the grid's dots, where the view puts them. A material's values are uniforms the GPU table doesn't reach, so these are the theme's on the CPU.</summary>
    private static CanvasMaterial Backing(BoardState state, UiThemeRoles roles)
    {
        float step = GridStep;
        while (step * state.Zoom < MinGridGap)
            step *= 2;

        CanvasMaterial backing = state.Backing ??= new CanvasMaterial(GridShader);
        backing.Set("backing", roles.Inset);
        backing.Set("dot", roles.TextDim with { A = 0.18f });
        backing.Set("area", state.Area.Size);
        backing.Set("pan", state.Pan);
        backing.Set("zoom", state.Zoom);
        backing.Set("step", step);
        return backing;
    }

    private void Box(Handle item, BoardState state, BoardBox box, bool frame)
    {
        Rect2 screen = state.ToScreen(box.Rect);
        Rect2 local = new(state.Local(screen.Position), screen.Size);
        Color colour = UiPaint.Category(box.Category);
        bool selected = state.Selected.Contains(box.Id);

        canvas.DrawRect(item, local, frame ? UiPaint.Mix(UiRole.Inset, colour, 0.08f) : UiPaint.CategoryTone(box.Category));
        Outline(item, local, selected ? UiRole.Accent : frame ? UiPaint.Faded(colour, 0.6f) : colour, selected ? 2 : 1);

        int size = (int)MathF.Round((frame ? UiType.Small : UiType.Body) * state.Zoom);
        bool editing = state.Editing == box.Id;
        if (size < MinFont)
            return;

        float pad = Pad * state.Zoom;
        if (!frame && box.Labelled && !editing)
        {
            Labelled(item, local, box, (int)MathF.Round(UiType.Small * state.Zoom), pad, colour);
            Flag(item, local, box, (int)MathF.Round(UiType.Caption * state.Zoom), pad);
            return;
        }

        Wrap(box.Text, size, local.Size.X - pad * 2);
        float lineHeight = size * LineGap;
        float top = frame ? local.Position.Y + pad : local.Position.Y + (local.Size.Y - _lines.Count * lineHeight) / 2;
        for (int i = 0; i < _lines.Count; i++)
        {
            var row = new Rect2(local.Position.X + pad, top + i * lineHeight, local.Size.X - pad * 2, lineHeight);
            if (frame)
                canvas.DrawTextStyledLeft(item, row, _lines[i], UiRole.TextDim, size);
            else
                canvas.DrawTextStyled(item, row, _lines[i], UiRole.Text, size);
        }

        if (editing && (state.SinceCaretMove < 0.5f || (int)(state.Clock * 2) % 2 == 0))
            Caret(item, local, frame, top, lineHeight, size, pad);
        Flag(item, local, box, (int)MathF.Round(UiType.Caption * state.Zoom), pad);
    }

    /// <summary>
    /// A box that says what it is: a header of its colour with its text left and its kind right, dark on it, and its
    /// value in an inset box under them.
    /// </summary>
    private void Labelled(Handle item, Rect2 local, BoardBox box, int size, float pad, Color colour)
    {
        float inner = pad * 0.6f, header = size * LineGap + inner * 0.6f;
        var head = new Rect2(local.Position, new Vector2(local.Size.X, header));
        canvas.DrawRect(item, head, colour);
        var text = new Rect2(head.Position.X + inner, head.Position.Y, head.Size.X - inner * 2, header);
        canvas.DrawTextStyledLeft(item, text, box.Text, UiRole.Inset, size);
        canvas.DrawTextStyledRight(item, text, box.Kind, UiPaint.Faded(UiRole.Inset, 0.7f), size);
        if (box.Value.Length == 0)
            return;

        var value = new Rect2(local.Position.X + inner, head.End.Y + inner, local.Size.X - inner * 2, local.End.Y - head.End.Y - inner * 2);
        canvas.DrawRect(item, value, UiRole.Inset);
        Outline(item, value, UiPaint.Faded(box.Heat ?? colour, box.Heat is not null ? 0.9f : 0.5f), box.Heat is not null ? 2 : 1);
        if (box.Heat is { } heat)
            canvas.DrawRect(item, new Rect2(local.Position.X, local.End.Y - 4, local.Size.X, 4), heat);
        canvas.DrawTextStyledLeft(item, new Rect2(value.Position.X + inner, value.Position.Y, value.Size.X - inner * 2, value.Size.Y), box.Value, UiRole.Text, size);
    }

    /// <summary>A box's flag: a square tag of its tone sitting on the box's top edge at the right, its word dark on it.</summary>
    private void Flag(Handle item, Rect2 local, BoardBox box, int size, float pad)
    {
        if (box.Flag.Length == 0 || size < MinFont)
            return;
        float height = size * 1.6f, width = UiTextMetrics.Width(box.Flag, size) + height * 0.8f;
        Color tone = box.FlagTone == FlagTone.Bad ? UiRole.Bad : UiRole.Warn;
        var tag = new Rect2(local.End.X - pad - width, local.Position.Y - height + height * 0.25f, width, height);
        canvas.DrawRect(item, tag, tone);
        canvas.DrawTextStyled(item, tag, box.Flag, UiRole.Inset, size);
    }

    private void Caret(Handle item, Rect2 local, bool frame, float top, float lineHeight, int size, float pad)
    {
        string last = _lines.Count > 0 ? _lines[^1] : "";
        float width = UiTextMetrics.Width(last, size);
        float x = frame ? local.Position.X + pad + width : local.Position.X + local.Size.X / 2 + width / 2;
        float y = top + Math.Max(_lines.Count - 1, 0) * lineHeight;
        if (_lines.Count == 0)
            y = top - lineHeight / 2;
        canvas.DrawRect(item, new Rect2(x + 1, y + (lineHeight - size) / 2, 2, size), UiRole.Accent);
    }

    /// <summary>Breaks text at spaces and newlines into <see cref="_lines"/>, each fitting <paramref name="width"/>.</summary>
    private void Wrap(string text, int size, float width)
    {
        _lines.Clear();
        foreach (string paragraph in text.Split('\n'))
        {
            string line = "";
            foreach (string word in paragraph.Split(' '))
            {
                string tried = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && UiTextMetrics.Width(tried, size) > width)
                {
                    _lines.Add(line);
                    line = word;
                }
                else
                    line = tried;
            }

            _lines.Add(line);
        }

        if (_lines.Count == 1 && _lines[0].Length == 0)
            _lines.Clear();
    }

    /// <summary>A line's colours: its start box's at the start, its end box's at the end, over its length on screen.</summary>
    private readonly record struct Fade(Color From, Color To, float Total)
    {
        public Color At(float s) => UiPaint.Mix(From, To, Total > 0 ? Math.Clamp(s / Total, 0, 1) : 0);
    }

    private void Link(Handle item, Board board, BoardState state, BoardLink link, List<Vector2> path, List<LineHop> hops, bool heads)
    {
        bool picked = state.SelectedLink == link;
        float width = picked ? LineWidth + 1 : LineWidth;
        float total = 0;
        for (int i = 1; i < path.Count; i++)
            total += Vector2.Distance(path[i - 1], path[i]) * state.Zoom;
        var fade = new Fade(picked ? UiRole.Accent : Tone(board, link.From), picked ? UiRole.Accent : Tone(board, link.To), total);

        int next = 0;
        float along = 0;
        for (int i = 1; i < path.Count && state.Underlay is null; i++)
        {
            Vector2 from = state.Local(state.ToScreen(path[i - 1])), to = state.Local(state.ToScreen(path[i]));
            int first = next;
            while (next < hops.Count && hops[next].Segment == i - 1)
                next++;
            Segment(item, from, to, hops, first, next, state.Zoom, fade, along, width);
            along += Vector2.Distance(from, to);
        }

        if (!heads)
            return;
        Arrow(item, state.Local(state.ToScreen(path[^2])), state.Local(state.ToScreen(path[^1])), fade.To);
        if (board.TwoWay(link))
            Arrow(item, state.Local(state.ToScreen(path[1])), state.Local(state.ToScreen(path[0])), fade.From);
    }

    private static Color Tone(Board board, int box) =>
        board.Find(box) is { } found ? UiPaint.Category(found.Category) : UiRole.TextDim;

    /// <summary>
    /// A straight piece of a line, <paramref name="start"/> along it on screen, bridged over each hop (hops[first..end],
    /// board distances along it) by a half circle, its colour fading along the whole line.
    /// </summary>
    private void Segment(Handle item, Vector2 from, Vector2 to, List<LineHop> hops, int first, int end, float zoom, Fade fade, float start, float width)
    {
        Vector2 along = to - from;
        float length = along.Length();
        if (length < 1)
            return;
        along /= length;
        // The bridge bulges up the screen (or left, on a level line's other side).
        Vector2 up = new(along.Y, -along.X);
        if (up.Y > 0 || (up.Y == 0 && up.X > 0))
            up = -up;

        float at = 0;
        Span<Vector2> arc = stackalloc Vector2[HopSteps + 1];
        for (int k = first; k < end; k++)
        {
            float middle = hops[k].At * zoom;
            // Two crossings closer than a bridge run straight through the second.
            if (middle - HopRadius < at)
                continue;
            Faded(item, from, along, at, middle - HopRadius, fade, start, width);
            Vector2 centre = from + along * middle;
            for (int step = 0; step <= HopSteps; step++)
            {
                float angle = MathF.PI * step / HopSteps;
                arc[step] = centre - along * (HopRadius * MathF.Cos(angle)) + up * (HopRadius * MathF.Sin(angle));
            }

            canvas.DrawPolyline(item, arc, fade.At(start + middle), width);
            at = middle + HopRadius;
        }

        Faded(item, from, along, at, length, fade, start, width);
    }

    /// <summary>A straight run from <paramref name="a"/> to <paramref name="b"/> along a piece, in short steps of its fading colour.</summary>
    private void Faded(Handle item, Vector2 from, Vector2 along, float a, float b, Fade fade, float start, float width)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling((b - a) / FadeStep));
        for (int k = 0; k < steps; k++)
        {
            float s0 = a + (b - a) * k / steps, s1 = a + (b - a) * (k + 1) / steps;
            canvas.DrawLine(item, from + along * s0, from + along * s1, fade.At(start + (s0 + s1) / 2), width);
        }
    }

    private void Arrow(Handle item, Vector2 from, Vector2 to, Color colour)
    {
        Vector2 along = to - from;
        if (along.LengthSquared() < 1)
            return;

        along = Vector2.Normalize(along);
        Vector2 side = new(-along.Y, along.X);
        const float Length = 14, Half = 7;
        canvas.DrawPolygon(item, [to, to - along * Length + side * Half, to - along * Length - side * Half], colour);
    }

    private void Handles(Handle item, Board board, BoardState state)
    {
        if (state.Gesture == BoardGestureKind.Link && board.Find(state.Target) is { } from)
        {
            Vector2 start = Board.Edge(from.Rect, state.Pointer);
            Vector2 tail = state.Local(state.ToScreen(start)), head = state.Local(state.ToScreen(state.Pointer));
            canvas.DrawLine(item, tail, head, UiRole.Accent, LineWidth);
            Arrow(item, tail, head, UiRole.Accent);
            return;
        }

        if (state.Gesture != BoardGestureKind.None || state.Editing != 0)
            return;

        if (board.Find(state.Hover) is not { } hover)
            return;

        Vector2 dot = state.Local(state.ToScreen(BoardInputSystem.HandleOf(hover.Rect)));
        canvas.DrawCircle(item, dot, state.HoverLinkHandle ? 6 : 4, state.HoverLinkHandle ? UiRole.Accent : UiRole.TextDim);

        if (state.HoverResize)
        {
            Rect2 screen = state.ToScreen(hover.Rect);
            Vector2 end = state.Local(screen.End);
            float size = BoardInputSystem.CornerSize;
            canvas.DrawPolygon(item, [end, end - new Vector2(size, 0), end - new Vector2(0, size)], UiRole.Accent);
        }
    }

    private void Outline(Handle item, Rect2 rect, Color colour, float width)
    {
        Vector2 p = rect.Position, s = rect.Size;
        canvas.DrawRect(item, new Rect2(p, new Vector2(s.X, width)), colour);
        canvas.DrawRect(item, new Rect2(p.X, p.Y + s.Y - width, s.X, width), colour);
        canvas.DrawRect(item, new Rect2(p, new Vector2(width, s.Y)), colour);
        canvas.DrawRect(item, new Rect2(p.X + s.X - width, p.Y, width, s.Y), colour);
    }
}
