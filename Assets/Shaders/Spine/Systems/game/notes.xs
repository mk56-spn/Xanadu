module game.notes;

// Playfield notes on the 3-Doll Spine (migrated from Assets/Shaders/Game/notes/notes.xs):
// Key notes, dash bars, chord lines, and landing dots drawn in one GPU-driven DynamicMesh pass.
// Doll 1 binds the inbox as a DynamicMesh slice; Doll 2 places each look's quad; Doll 3 lives in
// Fragments/game/notes.frag.xs.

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

    Entity ent = { fieldEntity[0], 1u };
    _spineComp_NoteField()[ent.id].area = noteArea;
    _spineComp_NoteField()[ent.id].targetCorner = noteTargetCorner;
    _spineComp_NoteField()[ent.id].targetSize = noteTargetSize;
    _spineComp_NoteField()[ent.id].modulate = noteModulate;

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
