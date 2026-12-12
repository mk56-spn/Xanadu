module misc.layers;
use engine.item;
use render.layers.pose;
use render.layers.tint;
use render.layers.hit_flash;
use render.layers.cel_shade;
use render.layers.depth_shade;
use render.layers.dissolve;
use render.layers.gloss_band;
use render.layers.halftone;
use render.layers.noise_grain;
use render.layers.outline;
use render.layers.rim_light;
use render.layers.smear_fade;
import xanadu.art;

// Every layer of render/layers/ on a tile of its own, in a 4 x 3 grid, and in the last tile three in a chain (cel
// shade, then grain, then an outline): how an item's look uses them, each a function of the colour so far. The pose
// swings, so the layers that follow it (facing, depth, speed) move.

public tag LayerTile;

/// Which tile of the grid an entity is: 0..11, left to right, top to bottom.
public component TileAt {
    uint at;
}

/// The colour every tile starts from, before its layers: warm, a little lighter towards the bottom.
float4 layerBase(ItemInput i)
{
    return float4(float3(0.85, 0.48, 0.32) * (0.8 + 0.3 * i.uv.y), 1.0);
}

/// One thread a frame; the tiles are spawned on the first.
system layers_start
    once
{
    list uint state[1];   // 1 once the tiles are made
    if (state[0] != 0u) return;
    state[0] = 1u;
    for (uint k = 0u; k < 12u; k++) {
        float2 cell = screenSize / float2(4.0, 3.0);
        float2 at = float2(float(k % 4u), float(k >> 2u)) * cell + cell * 0.1;
        let e = spawn;
        add LayerTile to e;
        add TileAt(k) to e;
        add Pose() to e;
        add DrawRect(rect: float4(at, cell * 0.8)) to e;
        add Target(FinalFrame) to e;
        add DrawOrder(1u) to e;
        if (k == 0u) add Tint(colour: float4(0.7, 1.0, 0.9, 1.0), flash: float4(1.0, 1.0, 1.0, 0.25)) to e;
        if (k == 1u) add HitFlash() to e;
        if (k == 2u || k == 11u) add CelShade(threeBands: 1u) to e;
        if (k == 3u) add DepthShade() to e;
        if (k == 4u) add Dissolve() to e;
        if (k == 5u) add GlossBand() to e;
        if (k == 6u) add Halftone() to e;
        if (k == 7u || k == 11u) add NoiseGrain() to e;
        if (k == 8u || k == 11u) add EdgeStroke() to e;
        if (k == 9u) add RimLight() to e;
        if (k == 10u) add SmearFade() to e;
    }
}

/// The pose swings: facing round, depth in front and behind, speed round a circle.
system layers_pose
    each entity e (inout Pose p) with LayerTile
{
    p.facing = sin(time * 0.8) * 1.5;
    p.depth = sin(time * 0.6);
    p.speed = float2(cos(time), sin(time)) * 200.0;
}

system layers_tint_look
    each fragment px of entity e (in Tint t) with LayerTile
{
    ItemInput i = itemInput(px);
    merge tintLayer(layerBase(i), i, t) into e.target with blend mix;
}

system layers_hit_flash_look
    each fragment px of entity e (in HitFlash f) with LayerTile
{
    ItemInput i = itemInput(px);
    merge hitFlashLayer(layerBase(i), i, f) into e.target with blend mix;
}

system layers_cel_shade_look
    each fragment px of entity e (in CelShade s, in Pose p, in TileAt t) with LayerTile
{
    if (t.at == 11u) discard;
    ItemInput i = itemInput(px);
    merge celShadeLayer(layerBase(i), i, s, p) into e.target with blend mix;
}

system layers_depth_shade_look
    each fragment px of entity e (in DepthShade d, in Pose p) with LayerTile
{
    ItemInput i = itemInput(px);
    merge depthShadeLayer(layerBase(i), i, d, p) into e.target with blend mix;
}

system layers_dissolve_look
    each fragment px of entity e (in Dissolve d) with LayerTile
{
    ItemInput i = itemInput(px);
    Dissolve moving = d;
    moving.amount = sin01(time * 0.5);
    merge dissolveLayer(layerBase(i), i, moving) into e.target with blend mix;
}

system layers_gloss_band_look
    each fragment px of entity e (in GlossBand g, in Pose p) with LayerTile
{
    ItemInput i = itemInput(px);
    merge glossBandLayer(layerBase(i), i, g, p) into e.target with blend mix;
}

system layers_halftone_look
    each fragment px of entity e (in Halftone h, in Pose p) with LayerTile
{
    ItemInput i = itemInput(px);
    merge halftoneLayer(layerBase(i), i, h, p) into e.target with blend mix;
}

system layers_noise_grain_look
    each fragment px of entity e (in NoiseGrain g, in TileAt t) with LayerTile
{
    if (t.at == 11u) discard;
    ItemInput i = itemInput(px);
    merge noiseGrainLayer(layerBase(i), i, g) into e.target with blend mix;
}

system layers_outline_look
    each fragment px of entity e (in EdgeStroke o, in TileAt t) with LayerTile
{
    if (t.at == 11u) discard;
    ItemInput i = itemInput(px);
    merge outlineLayer(layerBase(i), i, o) into e.target with blend mix;
}

system layers_rim_light_look
    each fragment px of entity e (in RimLight r, in Pose p) with LayerTile
{
    ItemInput i = itemInput(px);
    merge rimLightLayer(layerBase(i), i, r, p) into e.target with blend mix;
}

system layers_smear_fade_look
    each fragment px of entity e (in SmearFade s, in Pose p) with LayerTile
{
    ItemInput i = itemInput(px);
    merge smearFadeLayer(layerBase(i), i, s, p) into e.target with blend mix;
}

/// Three layers in a chain, as an item's own look calls them: each takes the colour the last one gave.
system layers_chain_look
    each fragment px of entity e (in CelShade s, in NoiseGrain g, in EdgeStroke o, in Pose p, in TileAt t) with LayerTile
{
    if (t.at != 11u) discard;
    ItemInput i = itemInput(px);
    float4 c = celShadeLayer(layerBase(i), i, s, p);
    c = noiseGrainLayer(c, i, g);
    c = outlineLayer(c, i, o);
    merge c into e.target with blend mix;
}
