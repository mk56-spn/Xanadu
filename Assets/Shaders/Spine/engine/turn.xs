module engine.turn;

// Points through a DrawTurn: how an entity's rect is moved, scaled and turned when it is drawn (Docs/xslang/reactive-ui.md §5).

/// Where a point of the rect is drawn.
public float2 turnPoint(DrawTurn t, float2 p) { return t.axes.xy * p.x + t.axes.zw * p.y + t.move; }

/// The point of the rect drawn at `p`; nowhere near it when it is drawn too thin to see.
public float2 unturnPoint(DrawTurn t, float2 p)
{
    float det = t.axes.x * t.axes.w - t.axes.y * t.axes.z;
    if (abs(det) < 1e-6) return float2(-1e9, -1e9);
    float2 v = p - t.move;
    return float2(t.axes.w * v.x - t.axes.z * v.y, t.axes.x * v.y - t.axes.y * v.x) / det;
}

/// The corners (left, top, right, bottom) of the box round what `corners` is drawn as.
public float4 turnBounds(DrawTurn t, float4 corners)
{
    float2 x0 = t.axes.xy * corners.x, x1 = t.axes.xy * corners.z, y0 = t.axes.zw * corners.y, y1 = t.axes.zw * corners.w;
    return float4(min(x0, x1) + min(y0, y1), max(x0, x1) + max(y0, y1)) + t.move.xyxy;
}

/// Whether an entity is drawn turned.
public bool isTurned(Entity e) { return has<DrawTurn>(e) && at<DrawTurn>(e)->turned != 0; }

/// A point of the target in the space of the entity's own rect; far away when the entity isn't drawn there.
public float2 pointOn(Entity e, float2 target)
{
    if (!isTurned(e)) return target;
    DrawTurn t = get<DrawTurn>(e);
    return any(target < t.outside.xy) || any(target >= t.outside.zw) ? float2(-1e9, -1e9) : unturnPoint(t, target);
}
