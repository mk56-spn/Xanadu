module game.notes;

// Playfield notes on the 3-Doll Spine (migrated from Assets/Shaders/Game/notes/notes.xs):
// Key notes, dash bars, chord lines, and landing dots drawn in one GPU-driven DynamicMesh pass.
// Doll 1 binds the inbox as a DynamicMesh slice; Doll 2 places each look's quad; Doll 3 (notes_look) shades it.

public const uint NOTE_KEY  = 0u;
public const uint NOTE_DASH = 1u;
public const uint NOTE_LINE = 2u;
public const uint NOTE_DOT  = 3u;

/// One note look in the playfield's units: quad basis (xAxis, yAxis, corner), kind, scale, tint, and shape params.
public struct NoteLook {
    float2 xAxis;
    float2 yAxis;
    float2 corner;
    uint kind;
    float scale;
    float4 tint;
    float4 shape;
};

public component NoteField {
    float2 area;
    float2 targetCorner;
    float2 targetSize;
    float4 modulate;
}

inbox NoteLook noteLooks;

[Default(1, 1)] uniform float2 noteArea;
[Default(0, 0)] uniform float2 noteTargetCorner;
[Default(1, 1)] uniform float2 noteTargetSize;
[Default(1, 1, 1, 1)] uniform float4 noteModulate;

// Doll 1: binds this frame's noteLooks inbox onto the NoteField entity via DynamicMesh (count from GPU inbox.count)
system notes_bind
    when noteLooks.count > 0u
    once
{
    list uint fieldEntity[1];
    if (fieldEntity[0] == 0u) {
        let e = spawn;
        add NoteField(area: noteArea, targetCorner: noteTargetCorner, targetSize: noteTargetSize, modulate: noteModulate) to e;
        add Target(FinalFrame) to e;
        add DrawOrder(120u) to e;
        fieldEntity[0] = e.id;
    }

    Entity ent = entityOf(fieldEntity[0]);
    at<NoteField>(ent.id)->area = noteArea;
    at<NoteField>(ent.id)->targetCorner = noteTargetCorner;
    at<NoteField>(ent.id)->targetSize = noteTargetSize;
    at<NoteField>(ent.id)->modulate = noteModulate;

    FrameSlice<NoteLook> slice;
    slice.baseAddr = uint64_t(noteLooks);
    slice.count = noteLooks.count;
    add DynamicMesh(slice) to ent;
}

// Doll 2: places the 6 corners (2 triangles) of each NoteLook quad on the target
system notes_corners
    each corner c < 6 of NoteLook l of entity e (in NoteField f)
{
    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float2 uv = quadUv[c.index % 6u];
    float2 toTarget = f.targetSize / max(f.area, float2(1e-6, 1e-6));
    float2 p = l.corner + l.xAxis * uv.x + l.yAxis * uv.y;
    float2 pixel = f.targetCorner + p * toTarget;
    float2 quadSize = float2(length(l.xAxis * toTarget), length(l.yAxis * toTarget));
    c.place(pixel, uv, (uv - float2(0.5, 0.5)) * quadSize, quadSize);
}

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
