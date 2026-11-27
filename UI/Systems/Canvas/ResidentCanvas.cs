namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// One node of a tree the host keeps on the GPU between frames
/// (Docs/host.md §5.3): where it sits in its parent, how much it fades
/// what it draws and everything under it, and the clip it gives its children.
/// The host works out the world placement itself, so a mount sends a node
/// only when it changes.
/// </summary>
public struct ResidentNode
{
    /// <summary>The parent's slot, or <see cref="ResidentTree.NoParent"/> for one hanging straight under the mount.</summary>
    public int Parent;

    /// <summary>Its place in the parent's space.</summary>
    public Transform2D Local;

    /// <summary>Multiplies its alpha and its subtree's.</summary>
    public float Opacity;

    /// <summary>When set, its children are cut to <see cref="Clip"/>, in its own space.</summary>
    public bool Clips;

    public Rect2 Clip;

    /// <summary>The theme and state its paints resolve with (<see cref="Xanadu.Ui.Ecs.Ui.UiPaint"/>).</summary>
    public ResidentPaint Paint;

    /// <summary>When set, the pointer can land on it: <see cref="Box"/>, in its own space.</summary>
    public bool TakesInput;

    public Rect2 Box;

    /// <summary>Counts up each time its slot is given to something new, so a hit read back late names the right one.</summary>
    public uint Generation;

    public readonly bool Same(in ResidentNode other) =>
        Parent == other.Parent && Local == other.Local && Opacity == other.Opacity && Clips == other.Clips &&
        (!Clips || Clip == other.Clip) && Paint == other.Paint && TakesInput == other.TakesInput &&
        (!TakesInput || Box == other.Box) && Generation == other.Generation;
}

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
/// A tree of drawn items the host keeps on the GPU for one mount: a slot per
/// item, each with its <see cref="ResidentNode"/>, and the order they draw in.
/// The mount writes what changed; the host places, orders and draws the lot
/// with no walk on the CPU.
/// </summary>
public interface IResidentTree
{
    /// <summary>A new slot drawing <paramref name="item"/>.</summary>
    int Add(Handle item);

    void Remove(int slot);

    void Set(int slot, in ResidentNode node);

    /// <summary>
    /// The slots that draw, in walk order (a parent before its subtree), each
    /// with its z within the mount: they draw by z, then in this order.
    /// </summary>
    void SetOrder(ReadOnlySpan<int> slots, ReadOnlySpan<int> z);

    /// <summary>Where the pointer is, in the tree's own space: the GPU tests it against every input slot.</summary>
    Vector2 Pointer { set; }

    /// <summary>The topmost input slot under the pointer, as the GPU last reported it.</summary>
    ResidentHit Hit { get; }
}

/// <summary>
/// What the pointer was over when the GPU last tested it: a slot and its generation (or none), and the pointer
/// it tested, so a press waits for the answer about where it went down. <see cref="Known"/> is false before any.
/// </summary>
public readonly record struct ResidentHit(int Slot, uint Generation, Vector2 Tested, bool Known)
{
    public static readonly ResidentHit None = new(-1, 0, default, false);

    public bool Any => Slot >= 0;
}

/// <summary>Shared values for <see cref="IResidentTree"/>.</summary>
public static class ResidentTree
{
    public const int NoParent = -1;
}
