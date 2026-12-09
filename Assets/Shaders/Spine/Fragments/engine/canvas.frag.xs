use engine.canvas;

// ── Pure SDF & Halo Helpers (Doll 3) ─────────────────────────────────────────
float canvasSdfBox(float2 p, float2 halfSz, float radius) {
    float r = min(radius, min(halfSz.x, halfSz.y));
    float2 q = abs(p) - (halfSz - float2(r, r));
    return length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - r;
}

float canvasSdfFilled(float d) {
    return saturate(0.5 - d);
}

float canvasLoopBlinn(float2 uv, float signDir) {
    float f = uv.x * uv.x - uv.y;
    float g = length(float2(ddx(f), ddy(f)));
    return saturate(0.5 - (f * signDir) / max(g, 1e-6));
}

float4 canvasHaloOf(Drawn p, float2 halfSz, float2 uv, float4 colour, uint glyphAtlasIdx) {
    float sigma = max(p.b.w, 0.5);
    float2 inner = max(halfSz - p.b.z, float2(1e-6, 1e-6));
    float2 uvPerPixel = (p.uv.zw - p.uv.xy) / (inner * 2.0);
    float spacing = min(0.6 * sigma, 2.0);
    int reach = min((int)ceil(3.0 * sigma / spacing), 12);
    float sum = 0.0, weights = 0.0;
    for (int y = -reach; y <= reach; y++) {
        for (int x = -reach; x <= reach; x++) {
            float2 offset = float2(float(x), float(y)) * spacing;
            float w = exp(-0.5 * dot(offset, offset) / (sigma * sigma));
            float2 at = uv + offset * uvPerPixel;
            bool inside = all(at >= p.uv.xy) && all(at <= p.uv.zw);
            sum += w * (inside ? canvasSampleTex(p.more.w, at, glyphAtlasIdx).a : 0.0);
            weights += w;
        }
    }
    colour.a *= saturate(sum / max(weights, 1e-6) * (float(p.more.z >> 16) / 1000.0));
    return colour;
}

// ── Doll 3 Fragment Systems ──────────────────────────────────────────────────

// Opaque early-Z pre-pass: pixel-aligned plain rects, pre-clipped in canvas_expand
[Opaque] [OrderDepth]
system canvas_prepass_look
    each fragment px of entity e (in CanvasOpaqueLook look, in DynamicMesh mesh)
{
    merge float4(px.normal, 1.0) into e.target;
}

// A run's colour at a pixel: box, disc, ring, halo, Loop-Blinn curve, bindless texture & glyph pages. What a look
// painting over a run (ItemLook) starts from.
float4 canvasColour(SpineFragmentInput px, CanvasLook look, DynamicMesh mesh)
{
    Drawn p = mesh.at<Drawn>(px.primId);
    // Hardware derivatives in uniform control flow before any branch
    float curveCover = canvasLoopBlinn(px.local, (p.more.z & FlagConcave) != 0u ? -1.0 : 1.0);

    float2 at = px.worldPos.xy;
    if (at.x < p.clip.x || at.y < p.clip.y || at.x >= p.clip.z || at.y >= p.clip.w) {
        discard;
    }

    float4 vertCol = float4(px.normal, px.worldPos.z);
    uint kind = p.more.z & 0xFFu;
    float2 halfSz = float2(length(p.a.zw), length(p.b.xy));
    float radius = p.b.z;
    float stroke = p.b.w;

    float4 result;
    if (kind == KindHalo) {
        result = canvasHaloOf(p, halfSz, px.uv, vertCol, look.glyphAtlasIdx);
    } else {
        float cover = 1.0;
        if (kind == KindTriangle && (p.more.z & FlagCurve) != 0u) {
            cover = curveCover;
        } else if (kind == KindRect) {
            float d = canvasSdfBox(px.local, halfSz, radius);
            cover = stroke > 0.0 ? (canvasSdfFilled(d) - canvasSdfFilled(d + stroke)) : canvasSdfFilled(d);
        } else if (kind == KindDisc) {
            float d = (length(px.local / max(halfSz, float2(1e-6, 1e-6))) - 1.0) * min(halfSz.x, halfSz.y);
            cover = stroke > 0.0 ? (canvasSdfFilled(d) - canvasSdfFilled(d + stroke)) : canvasSdfFilled(d);
        }

        result = vertCol;
        if (p.more.w != NoTexture)
            result *= canvasSampleTex(p.more.w, px.uv, look.glyphAtlasIdx);
        result.a *= cover;
    }
    return result;
}

// Ordered canvas look: every run no row's look paints over
[OrderDepth]
system canvas_ordered_look
    each fragment px of entity e (in CanvasLook look, in DynamicMesh mesh) without ItemLook
{
    merge canvasColour(px, look, mesh) into e.target with blend mix;
}
