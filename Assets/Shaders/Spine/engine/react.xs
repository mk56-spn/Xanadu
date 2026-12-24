module engine.react;

// Reactive state and motions (Docs/xslang/reactive-ui.md §6).
// Not part of the UI: any entity can react via `when`, `always` and `on` blocks in a scene or prefab.

/// One value on its way. As wide as any field: narrower ones leave the rest zero.
public struct Drive {
    float4 value;
    float4 speed;
    float4 target;
    float dt;
};

/// One driven field's resting base and current speed. The live value itself stays in the component's field.
public struct Lane {
    float4 base;
    float4 speed;
};

// `hash` is of the fields driven: another set of them takes its bases anew.
public component Motions4 { uint hash; Lane lanes[4]; }
public component Motions16 { uint hash; Lane lanes[16]; }
public component PrefabMotions4 { uint hash; Lane lanes[4]; }
public component PrefabMotions16 { uint hash; Lane lanes[16]; }

/// Closed-form damped spring, stable for any dt (including pause, seek and dropped frames).
/// Settles in ~`seconds`; `bounce` = 0 is critically damped, 0.2 gives a subtle lively overshoot.
public void spring(inout Drive d, float seconds, float bounce = 0.2)
{
    float t = max(d.dt, 0.0);
    float zeta = clamp(1.0 - bounce, 0.05, 1.5);
    float omega = 4.5 / max(seconds, 1e-3);
    float4 x0 = d.value - d.target;
    float4 v0 = d.speed;
    float4 x;
    float4 v;
    if (zeta < 0.999) {
        float wd = omega * sqrt(1.0 - zeta * zeta);
        float e = exp(-zeta * omega * t);
        float c = cos(wd * t);
        float s = sin(wd * t);
        float4 B = (v0 + zeta * omega * x0) / wd;
        x = e * (x0 * c + B * s);
        v = e * ((B * wd - x0 * (zeta * omega)) * c - (x0 * wd + B * (zeta * omega)) * s);
    } else if (zeta <= 1.001) {
        float e = exp(-omega * t);
        float4 B = v0 + omega * x0;
        x = e * (x0 + B * t);
        v = e * (B - omega * (x0 + B * t));
    } else {
        float r = sqrt(zeta * zeta - 1.0);
        float r1 = -omega * (zeta - r);
        float r2 = -omega * (zeta + r);
        float4 c2 = (v0 - r1 * x0) / (r2 - r1);
        float4 c1 = x0 - c2;
        float e1 = exp(r1 * t);
        float e2 = exp(r2 * t);
        x = c1 * e1 + c2 * e2;
        v = c1 * (r1 * e1) + c2 * (r2 * e2);
    }
    if (all(abs(x) < 1e-4) && all(abs(v) < 1e-4)) {
        d.value = d.target;
        d.speed = float4(0.0, 0.0, 0.0, 0.0);
    } else {
        d.value = d.target + x;
        d.speed = v;
    }
}

/// Exponential ease: 95% of the way to target in `seconds`, stable for any dt.
public void ease(inout Drive d, float seconds)
{
    float k = 1.0 - exp(-2.9957323 * max(d.dt, 0.0) / max(seconds, 1e-3));
    float4 next = lerp(d.value, d.target, k);
    d.speed = float4(0.0, 0.0, 0.0, 0.0);
    if (all(abs(next - d.target) < 1e-4)) d.value = d.target;
    else d.value = next;
}

// Type-erasing helpers so lowered reactions never need to know a field's type.
public float4 wide(float x)  { return float4(x, 0.0, 0.0, 0.0); }
public float4 wide(float2 x) { return float4(x.x, x.y, 0.0, 0.0); }
public float4 wide(float3 x) { return float4(x.x, x.y, x.z, 0.0); }
public float4 wide(float4 x) { return x; }
public float4 wide(uint x)   { return float4(asfloat(x), 0.0, 0.0, 0.0); }
public float4 wide(int x)    { return float4(asfloat(uint(x)), 0.0, 0.0, 0.0); }
public float4 wide(bool x)   { return float4(x ? 1.0 : 0.0, 0.0, 0.0, 0.0); }

public void narrow(inout float x, float4 v)  { x = v.x; }
public void narrow(inout float2 x, float4 v) { x = v.xy; }
public void narrow(inout float3 x, float4 v) { x = v.xyz; }
public void narrow(inout float4 x, float4 v) { x = v; }
public void narrow(inout uint x, float4 v)   { x = asuint(v.x); }
public void narrow(inout int x, float4 v)    { x = int(asuint(v.x)); }
public void narrow(inout bool x, float4 v)   { x = v.x != 0.0; }
