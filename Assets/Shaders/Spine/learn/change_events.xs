module learn.change_events;
use engine.item;
import xanadu.art;

// Structural-change events (Docs/xslang/spine.md §9.4g): 6 entities are spawned in a ring, four frames after their
// spawn Health and Glow are removed from them, and when the ring wraps the old entity is despawned. Consumers watch the
// six built-in streams (Spawned, Despawned, Added<Health>, Removed<Health>, TagAdded<Glow>, TagRemoved<Glow>); each
// event lights the next cell of its row, fading with age. Rows top to bottom: spawn (cyan), despawn (orange),
// Health added (green), Health removed (pink), Glow added (gold), Glow removed (blue).

component Health {
    float value;
}

tag Glow;

public tag ChangeBoard;

const uint RingSlots = 6u;
const uint BoardColumns = 64u;

// A once system owns the ring's lists; the two lifecycle systems below share them.
system change_state once
{
    list Entity ring[RingSlots];
    list uint born[RingSlots];
}

// Four frames after an entity is spawned, its components are removed (one playback, raising TagRemoved and Removed).
system change_retire once
{
    for (uint s = 0u; s < RingSlots; s++)
    {
        uint b = change_state.born[s];
        if (b != 0u && frameIndex - (b - 1u) == 4u)
        {
            Entity old = change_state.ring[s];
            if (has<Glow>(old)) remove Glow from old;
            if (has<Health>(old)) remove Health from old;
        }
    }
}

// Each frame: despawn the entity whose ring slot is about to be reused, then spawn and fill a new one (one playback,
// raising Despawned, Spawned, Added<Health> and TagAdded<Glow>).
system change_spawn after change_retire once
{
    uint slot = frameIndex & (RingSlots - 1u);
    uint b = change_state.born[slot];
    Entity old = change_state.ring[slot];
    if (b != 0u) despawn old;
    let e = spawn;
    add Health(value: 0.2 + 0.8 * float(frameIndex & 15u) / 15.0) to e;
    add Glow to e;
    change_state.ring[slot] = e;
    change_state.born[slot] = frameIndex + 1u;
}

// One consumer per built-in stream; each stamps the next cell with the frame it saw the event.
system see_spawned each event e of Spawned
{
    list uint cells[BoardColumns];
    list uint next[1];
    uint at;
    InterlockedAdd(next[0], 1u, at);
    if (e.entity.id != 0xFFFFFFFFu) cells[at & (BoardColumns - 1u)] = frameIndex + 1u;
}

system see_despawned each event e of Despawned
{
    list uint cells[BoardColumns];
    list uint next[1];
    uint at;
    InterlockedAdd(next[0], 1u, at);
    if (e.entity.id != 0xFFFFFFFFu) cells[at & (BoardColumns - 1u)] = frameIndex + 1u;
}

system see_health_added each event e of Added<Health>
{
    list uint cells[BoardColumns];
    list uint next[1];
    uint at;
    InterlockedAdd(next[0], 1u, at);
    if (e.entity.id != 0xFFFFFFFFu) cells[at & (BoardColumns - 1u)] = frameIndex + 1u;
}

system see_health_removed each event e of Removed<Health>
{
    list uint cells[BoardColumns];
    list float tone[BoardColumns];
    list uint next[1];
    uint at;
    InterlockedAdd(next[0], 1u, at);
    // The row carries the removed component's old value; the row's brightness shows it.
    uint cell = at & (BoardColumns - 1u);
    if (e.entity.id != 0xFFFFFFFFu)
    {
        cells[cell] = frameIndex + 1u;
        tone[cell] = e.old.value;
    }
}

system see_tag_added each event e of TagAdded<Glow>
{
    list uint cells[BoardColumns];
    list uint next[1];
    uint at;
    InterlockedAdd(next[0], 1u, at);
    if (e.entity.id != 0xFFFFFFFFu) cells[at & (BoardColumns - 1u)] = frameIndex + 1u;
}

system see_tag_removed each event e of TagRemoved<Glow>
{
    list uint cells[BoardColumns];
    list uint next[1];
    uint at;
    InterlockedAdd(next[0], 1u, at);
    if (e.entity.id != 0xFFFFFFFFu) cells[at & (BoardColumns - 1u)] = frameIndex + 1u;
}

system change_board_start once
{
    list uint state[1];
    if (state[0] == 0u)
    {
        let s = spawn;
        add ChangeBoard to s;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to s;
        add Target(FinalFrame) to s;
        add DrawOrder(0u) to s;
        state[0] = s.id + 1u;
        return;
    }
    at<DrawRect>(state[0] - 1u)->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
}

system change_board_look
    each fragment px of entity e with ChangeBoard
{
    ItemInput i = itemInput(px);
    float2 uv = i.uv;
    uint row = min(uint(uv.y * 6.0), 5u);
    uint col = min(uint(uv.x * float(BoardColumns)), BoardColumns - 1u);
    uint stamp = 0u;
    if (row == 0u) stamp = see_spawned.cells[col];
    else if (row == 1u) stamp = see_despawned.cells[col];
    else if (row == 2u) stamp = see_health_added.cells[col];
    else if (row == 3u) stamp = see_health_removed.cells[col];
    else if (row == 4u) stamp = see_tag_added.cells[col];
    else stamp = see_tag_removed.cells[col];
    float tone = row == 3u ? 0.45 + 0.55 * clamp(see_health_removed.tone[col], 0.0, 1.0) : 1.0;

    float2 f = frac(float2(uv.x * float(BoardColumns), uv.y * 6.0));
    float gap = step(0.1, f.x) * step(0.18, f.y);
    float3 rgb = float3(0.025, 0.03, 0.045);
    if (stamp != 0u)
    {
        uint now = frameIndex + 1u;
        float age = float(now > stamp ? now - stamp : 0u);
        float glow = exp(-age * 0.085);
        float3 tint = row == 0u ? float3(0.2, 0.85, 1.0)
            : row == 1u ? float3(1.0, 0.35, 0.2)
            : row == 2u ? float3(0.3, 1.0, 0.45)
            : row == 3u ? float3(1.0, 0.3, 0.85)
            : row == 4u ? float3(1.0, 0.82, 0.25)
            : float3(0.45, 0.55, 1.0);
        rgb = lerp(rgb, tint * tone * (0.25 + 0.75 * glow), gap);
    }
    rgb *= gap * 0.85 + 0.15;
    merge float4(rgb, 1.0) into e.target with blend mix;
}
