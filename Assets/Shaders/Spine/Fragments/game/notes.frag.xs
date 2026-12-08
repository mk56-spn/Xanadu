module game.notes.frag;
use game.notes;

// Doll 3 Fragment: shades key notes, dash bars + diamond, chord lines, and landing dots.
float noteSdBox(float2 p, float2 halfSz) {
    float2 q = abs(p) - halfSz;
    return length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0);
}

float noteSdRhombus(float2 p, float halfDiag) {
    return (abs(p.x) + abs(p.y) - halfDiag) * 0.70710678;
}

float4 noteOver(float4 fg, float4 bg) {
    float a = fg.a + bg.a * (1.0 - fg.a);
    float3 rgb = a > 1e-6 ? (fg.rgb * fg.a + bg.rgb * bg.a * (1.0 - fg.a)) / a : float3(0.0, 0.0, 0.0);
    return float4(rgb, a);
}

system notes_look
    each fragment px of entity e (in NoteField f, in DynamicMesh mesh)
{
    NoteLook l = mesh.at<NoteLook>(px.primId);
    float2 sz = px.rectSize;
    float2 p = px.local;
    float unitPx = l.scale * sz.x / max(length(l.xAxis), 1e-6);

    float4 col = float4(0.0, 0.0, 0.0, 0.0);
    if (l.kind == NOTE_KEY) {
        float edge = max(2.0 * unitPx, 1.0);
        float d = noteSdBox(p, sz * 0.5);
        float fill = saturate(0.5 - d);
        float border = saturate(0.5 - d) - saturate(0.5 - (d + edge));
        float4 fillCol = float4(l.tint.rgb, l.tint.a * fill);
        float4 borderCol = float4(1.0, 1.0, 1.0, l.tint.a * 0.8 * border);
        col = noteOver(borderCol, fillCol);
    } else if (l.kind == NOTE_DASH) {
        float corner = max(l.shape.z * unitPx, 4.0);
        float dBar = noteSdBox(p, l.shape.xy * unitPx * 0.5);
        float4 barCol = float4(l.tint.rgb, l.tint.a * saturate(0.5 - dBar));
        float dDia = abs(noteSdRhombus(p, corner)) - 1.0;
        float4 diaCol = float4(1.0, 1.0, 1.0, l.tint.a * saturate(0.5 - dDia));
        col = noteOver(diaCol, barCol);
    } else if (l.kind == NOTE_LINE) {
        float reach = sz.x * l.shape.x;
        float fade = reach > 0.0 ? saturate((px.uv.x * sz.x) / reach) : 1.0;
        col = float4(l.tint.rgb, l.tint.a * fade);
    } else {
        float r = min(sz.x, sz.y) * 0.5;
        float d = length(p) - r;
        col = float4(l.tint.rgb, l.tint.a * saturate(0.5 - d));
    }

    col *= f.modulate;
    if (col.a <= 0.0) discard;
    merge col into e.target with blend mix;
}
