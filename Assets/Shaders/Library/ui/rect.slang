// ui.rect: the box a UI is laid out in, by its corners in target pixels.
module rect;

/// A box by its corners, in target pixels.
public struct Rect
{
    public float2 topLeft;
    public float2 bottomRight;

    public __init() { topLeft = 0; bottomRight = 0; }
    public __init(float2 topLeft, float2 bottomRight) { this.topLeft = topLeft; this.bottomRight = bottomRight; }
    public __init(float left, float top, float right, float bottom) { topLeft = float2(left, top); bottomRight = float2(right, bottom); }

    public property float2 size { get { return bottomRight - topLeft; } }
    public property float2 centre { get { return (topLeft + bottomRight) * 0.5; } }

    public bool holds(float2 p) => all(p >= topLeft) && all(p < bottomRight);

    /// Whether this box overlaps `other`.
    public bool touches(Rect other) => all(topLeft < other.bottomRight) && all(bottomRight > other.topLeft);

    /// The box where this and `other` overlap (empty when `topLeft >= bottomRight`).
    public Rect intersect(Rect other) => Rect(max(topLeft, other.topLeft), min(bottomRight, other.bottomRight));

    /// Where `p` is across it: (0, 0) its top left, (1, 1) its bottom right, past those outside it.
    public float2 fraction(float2 p) => (p - topLeft) / max(size, float2(1e-6));

    /// How much of the pixel at `p` it covers, its corners rounded by `radius`.
    public float coverage(float2 p, float radius = 0)
    {
        float2 d = abs(p - centre) - size * 0.5 + radius;
        return saturate(0.5 - (length(max(d, float2(0))) + min(max(d.x, d.y), 0.0) - radius));
    }
}
