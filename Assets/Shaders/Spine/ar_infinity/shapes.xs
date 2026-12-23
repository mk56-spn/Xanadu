module ar_infinity.shapes;

// The sizes and shapes that every skin of a map's objects (ar_infinity/map, argon, aero, rafis, cookiezi, whitecat, cyber, apex, frost, winter) is made of. Colours are premultiplied.

const float DrawnRadius = 82.08;            // circle size 4 at 1080p, which the skins' sizes in pixels are for
/// The map's circle size, as a circle's radius in pixels.
public singleton Circles { float radius = 82.08; }
public float circleRadius() { return Circles.radius; }
/// What a skin's sizes in pixels are multiplied by.
public float circleScale() { return Circles.radius / DrawnRadius; }

public const float SpinnerRadius = 378;

public float4 over(float4 top, float4 below) { return top + below * (1 - top.a); }
public float4 paint(float3 c, float alpha) { return float4(c * alpha, alpha); }

/// From the nearest point of a segment to `p`.
public float2 offSegment(float2 p, float2 a, float2 b)
{
    float2 ab = b - a, ap = p - a;
    return ap - ab * saturate(dot(ap, ab) / max(dot(ab, ab), 1e-6));
}
public float distance2ToSegment(float2 p, float2 a, float2 b) { float2 off = offSegment(p, a, b); return dot(off, off); }
