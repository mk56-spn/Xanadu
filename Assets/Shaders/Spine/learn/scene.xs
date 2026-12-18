module learn.scene;
use engine.item;
use engine.scene;
import xanadu.art;

// The stack's own scene file: read when the stack starts, written by SAVE SCENE. Other files the game asks for with
// sceneLoad / sceneInstance / sceneSave are declared the same way.
scene Level = "learn/scene";

// Scenes, prefabs and saving (Docs/xslang/spine.md §9.4i). The entities come from Assets/Scenes/learn/scene.xscene:
// a root with four children, each wearing the saved Box, some Marked, two linked by the saved Link relation. The scene
// is loaded by the host when the stack starts. EDIT holds it still, PLAY lets it drift, STOP puts the edited scene
// back, and SAVE SCENE writes it back through the scene outbox, in chunks across frames.

[Saved] component Box {
    float2 at;
    float2 size;
    float3 colour;
}

[Saved] tag Marker;

[Saved] relation Link[64] by target {
    Entity target;
    float weight;
}

/// A loaded box needs what any drawn item wears; the dresser gives it those once (they are not saved, the scene says
/// only what the box is).
system scene_dress
    each entity e (in Box b)
    without DrawRect
{
    add DrawRect(rect: float4(b.at, b.size)) to e;
    add Target(FinalFrame) to e;
    add DrawOrder(0u) to e;
}

/// While PLAY runs the boxes drift; EDIT holds the world still, and STOP puts the snapshot back.
system scene_move
    after scene_dress
    each entity e (inout Box b, inout DrawRect r)
{
    b.at.x += (float(b.colour.r) * 2.0 - 1.0) * 14.0 * dt;
    b.at.y += (float(b.colour.b) * 2.0 - 1.0) * 18.0 * dt;
    float2 span = max(screenSize - b.size, float2(0.0, 0.0));
    b.at = clamp(b.at, float2(0.0, 0.0), span);
    r.rect = float4(b.at, b.size);
}

system scene_look
    each fragment px of entity e (in Box b) with DrawRect
{
    ItemInput i = itemInput(px);
    float3 rgb = b.colour;
    if (has<Marker>(e)) {
        float edge = min(min(i.uv.x, 1.0 - i.uv.x), min(i.uv.y, 1.0 - i.uv.y));
        if (edge < 0.05) rgb = float3(1.0, 0.96, 0.78);
    }
    let links = relations<Link>(e);
    if (links.count > 0u && i.uv.x < 0.07) {
        Link l = links[0];
        rgb = lerp(rgb, float3(0.2, 0.95, 0.95), 0.85);
    }
    merge float4(rgb, 1.0) into e.target with blend mix;
}
