using System.Collections;
using System.Collections.Generic;

namespace Xanadu.Ui.Ecs.Ui.Tree;

/// <summary>
/// A stack: its settings in the constructor, its children in the braces after it,
/// <c>new Row(gap: Space.Sm) { a, b, c }</c>. A sequence (a <c>Select</c>, a
/// helper's results) goes in among them, and a <c>null</c> (a child left out by a
/// condition) is skipped.
/// </summary>
/// <remarks>
/// A stack's braces hold its children, so the settings other specs take as
/// initializer properties (<c>free</c>, <c>hidden</c>, <c>style</c>) are constructor
/// arguments here. It is a collection only for the braces: it implements the non-generic
/// <see cref="IEnumerable"/>, so a stack added to another stack is one child, never
/// mistaken for a sequence of them.
/// </remarks>
public abstract class StackSpec(
    Flex layout,
    float gap,
    float pad,
    StackMainAlignment? main,
    StackCrossAlignment? cross,
    bool clip,
    float? width,
    float? height,
    Vector2? size,
    float grow,
    bool stretch,
    Tone? tone,
    UiCommand? cmd,
    string? tip,
    bool free,
    bool hidden,
    Action<UiNode>? style)
    : UiSpec(width, height, size, grow > 0 ? grow : layout.Grow, stretch || layout.Stretch, tone, cmd, tip), IEnumerable
{
    private readonly UiChildren _children = [];
    private readonly StackCrossAlignment? _cross = cross ?? layout.Cross;

    public void Add(UiSpec? child) => _children.Add(child);

    public void Add(IEnumerable<UiSpec?> children)
    {
        foreach (UiSpec? child in children)
            _children.Add(child);
    }

    IEnumerator IEnumerable.GetEnumerator() => _children.GetEnumerator();

    protected override void Built(UiNode node)
    {
        if (gap > 0)
            node.Gap(gap);
        if (pad > 0)
            node.Pad(pad);
        if (main is { } along)
            node.Main(along);
        if (_cross is { } across)
            node.Cross(across);
        if (clip)
            node.Clip();
        if (free)
            node.IgnoreLayout();
        if (hidden)
            node.Hidden();
        style?.Invoke(node);

        foreach (UiSpec child in _children)
            node.Add(child);
    }
}

/// <summary>Children stacked top to bottom, sized to them unless told otherwise.</summary>
public sealed class Column(
    Flex layout = default,
    float gap = 0,
    float pad = 0,
    StackMainAlignment? main = null,
    StackCrossAlignment? cross = null,
    bool clip = false,
    float? width = null,
    float? height = null,
    Vector2? size = null,
    float grow = 0,
    bool stretch = false,
    Tone? tone = null,
    UiCommand? cmd = null,
    string? tip = null,
    bool free = false,
    bool hidden = false,
    Action<UiNode>? style = null)
    : StackSpec(layout, gap, pad, main, cross, clip, width, height, size, grow, stretch, tone, cmd, tip, free, hidden, style)
{
    protected override UiNode Create(UiNode parent) => parent.Column();
}

/// <summary>Children side by side, sized to them unless told otherwise.</summary>
public sealed class Row(
    Flex layout = default,
    float gap = 0,
    float pad = 0,
    StackMainAlignment? main = null,
    StackCrossAlignment? cross = null,
    bool clip = false,
    float? width = null,
    float? height = null,
    Vector2? size = null,
    float grow = 0,
    bool stretch = false,
    Tone? tone = null,
    UiCommand? cmd = null,
    string? tip = null,
    bool free = false,
    bool hidden = false,
    Action<UiNode>? style = null)
    : StackSpec(layout, gap, pad, main, cross, clip, width, height, size, grow, stretch, tone, cmd, tip, free, hidden, style)
{
    protected override UiNode Create(UiNode parent) => parent.Row();
}

/// <summary>A themed panel: the panel fill, padding and spacing.</summary>
public sealed class Panel(
    Flex layout = default,
    StackCrossAlignment? cross = null,
    float? width = null,
    float? height = null,
    float grow = 0,
    bool stretch = false,
    string? tip = null)
    : StackSpec(layout, 0, 0, null, cross, false, width, height, null, grow, stretch, null, null, tip, false, false, null)
{
    protected override UiNode Create(UiNode parent) => parent.Panel();
}

/// <summary>Takes the room left in its stack, by <paramref name="grow"/>, pushing what follows to the far end.</summary>
public sealed class Spacer(float grow = 1) : UiSpec(grow: grow)
{
    protected override UiNode Create(UiNode parent) => parent.Column();
}

/// <summary>
/// A clipped viewport the wheel scrolls: the one child in its braces (a stack,
/// as tall as its content) hangs from the top edge and slides up under it.
/// Its own height never follows the child: give it one, or let it grow.
/// </summary>
public sealed class Scroll(
    float? width = null,
    float? height = null,
    float grow = 0,
    bool stretch = false,
    string? tip = null)
    : UiSpec(width, height ?? 0, null, grow, stretch, null, null, tip), IEnumerable
{
    private UiSpec? _content;

    public void Add(UiSpec? child)
    {
        if (child is null)
            return;
        if (_content is not null)
            throw new InvalidOperationException("A Scroll holds one child; put the rest in a stack inside it.");
        _content = child;
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        if (_content is not null)
            yield return _content;
    }

    protected override UiNode Create(UiNode parent) => parent.Column();

    protected override void Built(UiNode node)
    {
        node.Clip().Cross(StackCrossAlignment.Stretch).Main(StackMainAlignment.Start).With(new ScrollOffset());
        if (_content is not null)
            node.Add(_content);
    }
}

/// <summary>A row of choices with a pill behind the picked one that glides to the next (<see cref="UiNode.PillStrip"/>); pick with <c>Node.Pick()</c>.</summary>
public sealed class PillStrip(float gap = 0, StackCrossAlignment? cross = null, string? tip = null)
    : StackSpec(default, gap, 0, null, cross, false, null, null, null, 0, false, null, null, tip, false, false, null)
{
    protected override UiNode Create(UiNode parent) => parent.PillStrip();
}

/// <summary>
/// A bar dragging the size of the child before it (after it, with <paramref name="next"/>) along its stack
/// (<see cref="UiNode.Split"/>): at least <paramref name="min"/>, leaving the stack's growing children
/// <paramref name="rest"/>, folding away under half its least when <paramref name="folds"/>.
/// </summary>
public sealed class Split(float min, float rest, float @default, bool next = false, bool folds = false) : UiSpec
{
    protected override UiNode Create(UiNode parent) => parent.Split(min, rest, @default, next, folds);
}
