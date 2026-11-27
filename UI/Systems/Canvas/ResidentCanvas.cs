namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// What a node's paints resolve with on the GPU: its theme's row in the table, its state, and when its hover fade and
/// press flash started (on the renderer's clock, <see cref="Xanadu.Core.Tweens.ClipClocks.Seconds"/>).
/// </summary>
public record struct ResidentPaint(uint Theme, uint State, float HoverAt, float PressAt)
{
    public const uint Hovered = 1, Picked = 2, Disabled = 4, Pressed = 8;

    /// <summary>Long ago, so no fade or flash shows.</summary>
    public const float Never = -1e9f;

    public static ResidentPaint Rest(uint theme) => new(theme, 0, Never, Never);
}

/// <summary>
/// A tree of drawn items the host keeps on the GPU for one mount: a row per item, a column per component of it
/// (Docs/render-graph.md "UI layout and hits on the GPU"), and the order they draw in.
/// The mount writes what changed; the host places, orders and draws the lot
/// with no walk on the CPU.
/// </summary>
public interface IResidentTree
{
    /// <summary>
    /// A new row drawing <paramref name="item"/>. Its components start empty: under the mount, at the origin, unfaded,
    /// cutting nothing, at rest in theme 0, not taking the pointer.
    /// </summary>
    int Add(Handle item);

    void Remove(int slot);

    /// <summary>The row it hangs under, or <see cref="ResidentTree.NoParent"/> for straight under the mount.</summary>
    void SetParent(int slot, int parent);

    /// <summary>Its place in its parent's space.</summary>
    void SetPlace(int slot, in Transform2D local);

    /// <summary>Multiplies its alpha and its subtree's.</summary>
    void SetFade(int slot, float opacity);

    /// <summary>The cut it gives its children, in its own space; null cuts nothing.</summary>
    void SetCut(int slot, Rect2? cut);

    /// <summary>The theme and state its paints resolve with (<see cref="Xanadu.Ui.Ecs.Ui.UiPaint"/>).</summary>
    void SetPaint(int slot, in ResidentPaint paint);

    /// <summary>Where the pointer lands on it, in its own space; null lets the pointer through.</summary>
    void SetHitBox(int slot, Rect2? box);

    /// <summary>
    /// The slots that draw, in walk order (a parent before its subtree), each
    /// with its z within the mount: they draw by z, then in this order.
    /// </summary>
    void SetOrder(ReadOnlySpan<int> slots, ReadOnlySpan<int> z);

    /// <summary>Where the pointer is, in the tree's own space: the GPU's hit system tests it against every row taking it.</summary>
    Vector2 Pointer { set; }

    /// <summary>The topmost row under the pointer, as the GPU last reported it (a row given out again since is no answer).</summary>
    ResidentHit Hit { get; }
}

/// <summary>
/// What the pointer was over when the GPU last tested it: a row (or none), and the pointer it tested, so a press waits
/// for the answer about where it went down. <see cref="Known"/> is false before any.
/// </summary>
public readonly record struct ResidentHit(int Slot, Vector2 Tested, bool Known)
{
    public static readonly ResidentHit None = new(-1, default, false);

    public bool Any => Slot >= 0;
}

/// <summary>Shared values for <see cref="IResidentTree"/>.</summary>
public static class ResidentTree
{
    public const int NoParent = -1;
}
