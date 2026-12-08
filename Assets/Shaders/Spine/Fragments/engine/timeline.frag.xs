module engine.timeline.frag;
use engine.timeline;

float tlRectCoverage(float4 r, float2 p) {
    float2 d = max(r.xy - p, p - r.zw);
    return saturate(0.5 - max(d.x, d.y));
}

float tlPolyDistance(uint start, uint count, float2 p) {
    float d2 = 1e20;
    float s = 1.0;
    for (uint i = 0u, j = count - 1u; i < count; j = i, i++) {
        float2 a = tlPoints[start + j];
        float2 b = tlPoints[start + i];
        float2 e = b - a;
        float2 w = p - a;
        float2 q = w - e * saturate(dot(w, e) / max(dot(e, e), 1e-12));
        d2 = min(d2, dot(q, q));
        bool c1 = p.y >= a.y;
        bool c2 = p.y < b.y;
        bool c3 = e.x * w.y > e.y * w.x;
        if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
    }
    return s * sqrt(d2);
}

system timeline_look
    each fragment px of entity e (in TimelineLook look, in DynamicMesh mesh)
{
    TimelineMark m = mesh.at<TimelineMark>(px.primId);
    float2 p = px.local;
    uint kind = m.look.x;
    float w = tlWidthOf(m), top = m.place.z, bottom = m.place.w, middle = (top + bottom) * 0.5;
    float cover = 0.0;
    float4 c = m.colour;

    if (kind == TL_LINE || kind == TL_PLAYHEAD) {
        float x = tlXOf(m.place.x);
        if ((m.look.z & TL_CLAMPED) != 0u || kind == TL_PLAYHEAD)
            x = clamp(x, tlAxis.z, tlAxis.w);
        cover = tlRectCoverage(float4(x - w * 0.5, top, x + w * 0.5, bottom), p);
        if (kind == TL_PLAYHEAD && m.other.x > 0.0)
            cover = max(cover, tlRectCoverage(float4(x - m.other.x * 0.5, top - 4.0, x + m.other.x * 0.5, top - 4.0 + m.other.x), p));
    } else if (kind <= TL_KEY_CIRCLE) {
        float2 d = abs(p - float2(tlXOf(m.place.x) + m.other.y, middle));
        float edge = kind == TL_KEY_SQUARE ? max(d.x, d.y) : (kind == TL_KEY_DIAMOND ? (d.x + d.y) * 0.70710678 : length(d));
        float r = kind == TL_KEY_DIAMOND ? w * 0.70710678 : w;
        cover = (m.look.z & TL_OUTLINE) != 0u ? saturate(m.other.x * 0.5 + 0.5 - abs(r - edge)) : saturate(r - edge + 0.5);
    } else if (kind == TL_BAR || kind == TL_GRADIENT) {
        float2 x = tlAcross(m);
        cover = tlRectCoverage(float4(x.x, top, x.y, bottom), p);
        if ((m.look.z & TL_OUTLINE) != 0u)
            cover = min(cover, 1.0 - tlRectCoverage(float4(x.x + w, top + w, x.y - w, bottom - w), p));
        if (kind == TL_GRADIENT)
            c = lerp(m.colour, m.other, saturate((p.y - top) / max(bottom - top, 1.0)));
    } else if (kind == TL_POLYGON) {
        float2 anchor = float2((m.look.z & TL_PIXELS) != 0u ? m.place.x : tlXOf(m.place.x), m.place.z);
        cover = saturate(0.5 - tlPolyDistance(m.look.y, uint(m.place.w), p - anchor));
    } else {
        float from = tlXOf(m.place.x), to = tlXOf(m.place.y);
        float halfH = TL_HAIR_HALF;
        if (kind == TL_STEP_BAND && to - from >= TL_MIN_SHAPE && p.x >= to - TL_STEP_TICK) {
            halfH = (bottom - top) * 0.5 - 1.0;
        } else if (kind == TL_BAND && to - from >= TL_MIN_SHAPE) {
            float u = saturate((p.x - from) / max(to - from, 1e-6)) * float(TL_SAMPLES - 1u);
            uint a = uint(floor(u));
            uint b = min(a + 1u, TL_SAMPLES - 1u);
            float spd = lerp(tlCurves[m.look.y + a], tlCurves[m.look.y + b], u - float(a));
            if (spd < 0.0) c = m.other;
            halfH = max(TL_HAIR_HALF, abs(spd) * max((bottom - top) * 0.5 - TL_ROW_PAD, TL_HAIR_HALF));
        }
        cover = tlRectCoverage(float4(from, middle - halfH, to, middle + halfH), p);
    }

    if (cover <= 0.0) discard;
    merge float4(c.rgb, c.a * cover) into e.target with blend mix;
}
