module misc.stored_texture;
import xanadu.art;

// A texture kept as shader data: Assets/ShaderData/misc/icon.xsd holds 256x256 pixels, one packed RGBA8 uint each,
// and fills this buffer when the plan loads. The look reads the pixels straight out of the buffer.
const uint IconSide = 256u;

pool Buffer icon[1] { type: uint, rows: 65536, file: "misc/icon" };

public tag StoredTexture;

/// One thread: the first frame makes the picture's entity, every frame it covers the target.
system stored_texture_start
    once
{
    list uint state[1];   // the entity's id + 1
    if (state[0] == 0u) {
        let shown = spawn;
        add StoredTexture to shown;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to shown;
        add Target(FinalFrame) to shown;
        state[0] = shown.id + 1u;
        return;
    }
    at<DrawRect>(state[0] - 1u)->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
}

/// The icon, square in the middle, spinning gently, over a dark ground.
system stored_texture_look
    each fragment px of entity e with StoredTexture
{
    ItemInput i = itemInput(px);
    float side = min(i.canvas.size.x, i.canvas.size.y) * 0.8;
    float2 p = i.canvas.centred / side;
    float a = sin(time) * 0.3;
    p = float2(p.x * cos(a) - p.y * sin(a), p.x * sin(a) + p.y * cos(a));
    float2 uv = p + 0.5;
    colour ground = lerp(colours.midnightBlue, colours.darkSlateBlue, i.uv.y);
    colour shown = ground;
    if (all(uv >= 0.0) && all(uv < 1.0)) {
        uint2 t = uint2(uv * float(IconSide));
        uint w = icon[t.y * IconSide + t.x];
        float4 c = float4(w & 0xFFu, (w >> 8u) & 0xFFu, (w >> 16u) & 0xFFu, w >> 24u) / 255.0;
        shown = lerp(ground, colour(float4(c.rgb, 1.0)), c.a);
    }
    merge shown into e.target with blend mix;
}
