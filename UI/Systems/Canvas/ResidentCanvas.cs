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
    /// A new row drawing <paramref name="item"/>: under the mount, at rest in theme 0, and every column at its rest.
    /// </summary>
    int Add(Handle item);

    void Remove(int slot);

    /// <summary>The row it hangs under, or <see cref="ResidentTree.NoParent"/> for straight under the mount.</summary>
    void SetParent(int slot, int parent);

    /// <summary>The theme and state its paints resolve with (<see cref="Xanadu.Ui.Ecs.Ui.UiPaint"/>).</summary>
    void SetPaint(int slot, in ResidentPaint paint);

    /// <summary>
    /// The tree's column <paramref name="name"/> (<see cref="ResidentColumns"/>), made on first asking: every row has a
    /// value in it, <paramref name="rest"/> until set. The mount's mirror fills the columns of the components it mirrors.
    /// </summary>
    ResidentColumn<T> Column<T>(string name, T rest) where T : unmanaged;

    /// <summary>
    /// The slots that draw, in walk order (a parent before its subtree), each
    /// with its z within the mount: they draw by z, then in this order.
    /// </summary>
    void SetOrder(ReadOnlySpan<int> slots, ReadOnlySpan<int> z);

    /// <summary>Where the pointer is, in the tree's own space: the GPU's hit system tests it against every row taking it.</summary>
    Vector2 Pointer { set; }

    /// <summary>How many times the store's pointer has pressed: when it moves on, the canvas latches what is under it.</summary>
    uint Presses { set; }

    /// <summary>The topmost row under the pointer, as the GPU last reported it (a row given out again since is no answer).</summary>
    ResidentHit Hit { get; }

    /// <summary>The renderer's frame now being sent: what the mount sends now goes up with it.</summary>
    long Frame { get; }

    /// <summary>The frame the GPU's layout last read back (<see cref="TryLaid"/>) was worked out in, a few frames ago; -1 before any.</summary>
    long LaidFrame { get; }

    /// <summary>
    /// A row's box in its own space (min x, y, max x, y) and its place in its parent, as the GPU's layout last left them;
    /// false before any came back, or when the row was given out again since.
    /// </summary>
    bool TryLaid(int slot, out Vector4 box, out Vector2 position);

    /// <summary>Where the pointer was in a row's box when its layout came back (<see cref="TryLaid"/>), and the pointer tested then.</summary>
    bool TryPointed(int slot, out ResidentPointer pointer, out Vector2 tested);
}

/// <summary>
/// Where the pointer is in a row's laid box, as the canvas stack's <c>PointerIn</c> (hits.slang): the pointer as a fraction
/// of the box and how that moves per unit along x; per unit along y, the cut's state (0 uncut, 1 cutting, 2 cut away) and
/// 1 when the row draws nothing; and the rect the cut leaves (min x, y, max x, y).
/// </summary>
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly record struct ResidentPointer(Vector4 AtAndPerX, Vector4 PerYAndCut, Vector4 Left);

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
