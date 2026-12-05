// Ghost trails from motion vectors. A torus of real triangles (xanadu.mesh's pool) tumbles and
// swings round a figure of eight. Its placement lives in a list, turned on from its own last
// frame (`before`, a list history). Its draw writes two images at once: the lit colour, and each
// pixel's motion in pixels a second, found by taking the pixel's world point back into the torus
// with this frame's placement, out again with last frame's, and through the camera.
// `ghost` keeps a fading memory of that motion (`trail`, through its own history) and adds a
// glow wherever something has recently moved, so the torus leaves a tinted ghost behind it.
import xanadu;

const uint PAGES = 16;                    // pages the torus's 32 x 32 grid takes (mesh.pagesFor)
[Cached] block Meshes pool[PAGES];

list Placement3 placed[1];
[History(placed)] list Placement3 before;

image float4 shown;
image float2 motion;
image float2 trail;
[History(trail)] image float2 trailBefore;
image float4 seen;

/// How much of the ghost is left after a second.
[Default(0.002)] uniform float linger;
/// Motion (pixels a second) that makes the glow full.
[Default(1500)] uniform float full;
[Default(0.25, 0.55, 1, 1)] uniform colour glow;
/// Turns a second about x and y.
[Default(1.3, 2.1)] uniform float2 spin;

// Laid out for a quad 810 px tall; `scale` fits it to the real one.
Camera camera(float scale) { return Camera(1400 * scale).orbited(0, 0.25); }

system make each i < PAGES * 128 in groups of 128 writes pool
{
    pool.grid(Torus(150, 50), i, uint2(32), 0, 0);
}

/// Last frame's placement, turned on and swung along the figure of eight.
system move once reads before writes placed
{
    Placement3 p = before[0];
    p.angles.xy += spin * dt;
    p.offset = float3(sin(time * 0.9) * 520, sin(time * 1.8) * 170, 0);
    p.scale = 1;
    placed[0] = p;
}

/// This frame's or last frame's placement, fitted to a quad `scale` times the laid-out one.
Placement3 fitted(Placement3 p, float scale)
{
    p.offset *= scale;
    p.scale = scale;
    return p;
}

/// The torus, lit, and how far each of its pixels moved since last frame.
system torus launch grid(PAGES, 1) cell page each meshlet m (128 corners, 128 triangles) counts pool.counts()
    reads pool, placed, before writes shown, motion
{
    float scale = m.corner.rest.size.y / 810;
    m = pool.pulled(m, fitted(placed[0], scale), camera(scale));
    raster m

    each fragment ItemInput f
    {
        float scale = f.rest.size.y / 810;
        Camera eye = camera(scale);
        float3 was = fitted(before[0], scale).toWorld(fitted(placed[0], scale).toLocal(f.world));
        merge mesh.lit(f, eye, colours.oklch(0.75, 0.13, 0.08), 40) into shown;
        merge (eye.projected(f.world) - eye.projected(was)) / max(dt, 1e-4) into motion;
    }
}

/// The ghost: each pixel keeps the stronger of what moves there now and what moved there
/// before, faded; then the glow is laid under the torus.
system ghost each pixel px in seen reads motion, trailBefore, shown writes trail
{
    float2 now = motion[px.at];
    float2 then = trailBefore[px.at] * pow(linger, dt);
    float2 kept = length(now) > length(then) ? now : then;
    trail[px.at] = kept;

    float4 under = float4(colours.midnightBlue.rgb, 1);
    float4 lit = float4(under.rgb + glow.rgb * saturate(length(kept) / full), 1);
    float4 front = shown[px.at];
    px.value = front + lit * (1 - front.a);
}

present(seen);
