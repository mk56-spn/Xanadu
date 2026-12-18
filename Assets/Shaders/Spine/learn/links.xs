module learn.links;
use engine.item;
import xanadu.art;

// Links and indexed components (Docs/xslang/spine.md §9.4h): four owners own 36 items. Each item wears Team (an
// indexed component: items are grouped in four columns by its value) and Owner (a link component: the owner it links
// to, drawn as the owner's incoming bar and row of dots). Team 2's items are marked by a filtered query
// (`where Team == 2u`) and glow. The index is rebuilt at the frame's start from the columns, so the board settles on
// frame 2.

indexed component Team { uint team; }
link component Owner { Entity target; }

component OwnerLook { float2 at; float4 colour; }
component ItemGlow { float glow; }

public tag LinksBoard;

const uint Owners = 4u;
const uint Teams = 4u;
const uint PerTeam = 9u;

/// One thread: the first frame makes the board, the owners and the items; every frame the board covers the target.
system links_start once
{
    list uint state[1]; // board id + 1
    if (state[0] == 0u) {
        let board = spawn;
        add LinksBoard to board;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to board;
        add Target(FinalFrame) to board;
        add DrawOrder(0u) to board;
        state[0] = board.id + 1u;

        Entity o0 = spawn;
        add OwnerLook(at: float2(0.13, 0.17), colour: float4(0.95, 0.35, 0.35, 1.0)) to o0;
        Entity o1 = spawn;
        add OwnerLook(at: float2(0.38, 0.17), colour: float4(0.95, 0.75, 0.25, 1.0)) to o1;
        Entity o2 = spawn;
        add OwnerLook(at: float2(0.63, 0.17), colour: float4(0.25, 0.85, 0.55, 1.0)) to o2;
        Entity o3 = spawn;
        add OwnerLook(at: float2(0.88, 0.17), colour: float4(0.35, 0.55, 0.95, 1.0)) to o3;

        for (uint team = 0u; team < Teams; team++) {
            for (uint k = 0u; k < PerTeam; k++) {
                let item = spawn;
                uint which = (k * 3u + team * 2u) % Owners;
                Entity owner = o0;
                if (which == 1u) owner = o1;
                else if (which == 2u) owner = o2;
                else if (which == 3u) owner = o3;
                add Team(team: team) to item;
                add Owner(target: owner) to item;
                add ItemGlow(glow: 0.0) to item;
            }
        }
        return;
    }
    at<DrawRect>(state[0] - 1u)->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
}

/// A filtered query: only team 2's entities come out of the index's bucket.
system links_glow
    each entity e (inout ItemGlow g) where Team == 2u
{
    g.glow = 1.0;
}

float4 linksShade(ItemInput i)
{
    float2 uv = i.uv;
    float3 rgb = float3(0.035, 0.04, 0.06);

    // Four team columns: the tiles are the i-th indexed entity of each team's value.
    for (uint t = 0u; t < Teams; t++) {
        uint n = indexCount<Team>(t);
        float3 teamColour = 0.5 + 0.5 * cos(6.2831853 * (float(t) / 4.0 + float3(0.0, 0.33, 0.67)));
        float left = 0.04 + float(t) * 0.24;
        for (uint k = 0u; k < n; k++) {
            Entity item = indexEntity<Team>(t, k);
            uint col = k % 3u, row = k / 3u;
            float2 cell = float2(left + 0.035 + float(col) * 0.080, 0.45 + float(row) * 0.17);
            float2 d = abs(uv - cell) / float2(0.033, 0.068);
            if (all(d < 1.0)) {
                float glow = get<ItemGlow>(item).glow;
                float3 c = teamColour * (0.45 + 0.55 * glow);
                if (glow > 0.5 && all(d < 0.30)) c = float3(0.95, 0.98, 1.0);
                float edge = 1.0 - smoothstep(0.86, 0.98, max(d.x, d.y));
                rgb = lerp(rgb, c * edge, 0.95);
                break;
            }
        }
    }

    // Each owner that has incoming links: its card, a bar sized by incomingCount, and one dot per incoming entity.
    uint ownerCount = indexValueCount<Owner>();
    for (uint o = 0u; o < ownerCount; o++) {
        Entity owner = indexValue<Owner>(o);
        OwnerLook look = get<OwnerLook>(owner);
        uint inc = incomingCount<Owner>(owner);
        float2 half = float2(0.085, 0.090);
        if (all(abs(uv - look.at) < half)) {
            float3 c = look.colour.rgb * (0.35 + 0.65 * float(inc) / 12.0);
            rgb = lerp(rgb, c, 0.95);
        }
        float2 barAt = look.at + float2(0.0, 0.125);
        float2 barD = abs(uv - barAt) / float2(0.085, 0.012);
        if (all(barD < 1.0)) {
            float filled = float(inc) / 12.0;
            float3 c = barD.x < filled ? look.colour.rgb : float3(0.13, 0.14, 0.17);
            rgb = lerp(rgb, c, 0.95);
        }
        for (uint j = 0u; j < inc; j++) {
            Entity source = incomingEntity<Owner>(owner, j);
            if (source.id == 0xFFFFFFFFu) break;
            float2 dotAt = look.at + float2(-0.068 + float(j % 8u) * 0.019, 0.046 + float(j / 8u) * 0.020);
            if (all(abs(uv - dotAt) < float2(0.008, 0.013))) {
                rgb = lerp(rgb, float3(0.92, 0.95, 1.0), 0.9);
            }
        }
    }
    return float4(rgb, 1.0);
}

system links_look
    each fragment px of entity e with LinksBoard
{
    ItemInput i = itemInput(px);
    merge linksShade(i) into e.target with blend mix;
}
