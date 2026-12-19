module misc.ui_wall;
use ui.ui2d;
use engine.input;

// UI WALL: a stress test of the Spine's world and ui2d's layout. Up to a million ui2d nodes in one tree: towers of
// rows, columns and grids nested every which way, some deep and thin (up to 488 levels), some wide and bushy, each
// grown on the GPU from its own seed, a batch of towers a frame, and laid out every frame by ui2d's tower way (a warp a
// tower). Every leaf breathes, a little bigger and smaller each frame, and every caption's timer and typing change its
// width, so every container refits every frame. In 3D, as the old wall: each tower stands where its slot falls on a
// spiral round the middle, most upright facing in, some hung overhead tipped down, some flat on the floor, each row a
// quad standing `rise` a level out of its tower, drawn with depth into a Surface entity shown on the stage (wall3d
// below). The eye stands in the middle and turns. Captions show as bars.
//
// Open it with ./run.sh shaders --open=Spine/misc/ui_wall; bench it with Tools/Bench/Spine/ui_wall.json.

world { pool: 1610612736 }

public const uint WallMostRows = 1048576u;
public const uint WallMostTowers = 32768u;
public const uint WallMostTowerRows = 400u;     // a bushy tower's budget at most
public const uint WallDeepest = 488u;           // the deepest a container sits in its tower
public const float WallTowerGap = 18.0;
public const float WallSlot = 1800.0;           // spiral length a tower takes (plaza.xs); a wider tower is shrunk to 85% of it
public const float WallInner = 2500.0;          // where the spiral starts, from the middle
public const float WallRingGap = 2200.0;        // between one turn of it and the next
public const float WallCaptionSize = 14.0;
public const float WallTypedPerSecond = 8.0;
public const uint WallMostQuads = 150000u;   // quads in view a frame, the floor's included (80 bytes each in the frame arena)

/// How many rows to make, up to 1,048,576.
[Default(500000)] uniform uint items;
/// Every seed makes other towers.
[Default(1)] uniform uint seed;
/// Rows grown a frame: the playback's command stream holds about six a row.
[Default(16384)] uniform uint growth;
/// How much every leaf grows and shrinks, as a share of its size at rest (0: still, captions' timers and typing too).
[Default(0.25)] uniform float breathe;
/// Breaths a second.
[Default(0.5)] uniform float breathRate;
/// The eye's height over the floor, how fast it walks (pixels a second), its tip at the start and field of view.
[Default(300)] uniform float eyeHeight;
[Default(700)] uniform float cameraPace;
[Default(-0.1)] uniform float pitch;
[Default(1.1)] uniform float cameraFov;
/// How far each level stands out of its tower, pixels.
[Default(8)] uniform float rise;

/// What a tower's container is, and what a leaf shows: one tag each.
public tag WallBox;
public tag WallCaption;
public tag WallButton;
public tag WallSwatch;
public tag WallMeter;
public tag WallToggle;

/// A leaf's size at rest (breathing scales it), its tower and level.
public component WallLeaf {
    float2 rest;
    uint tower;
    uint level;
}

/// How a wall node is painted: its colour and corner radius.
public component WallLook {
    float4 colour;
    float radius;
    uint tower;
}

/// The eye the wall is seen through: where it stands, its turn (eye.w); its tip, focal length and aspect (lens).
public component WallScene {
    float4 eye;
    float4 lens;
}

/// The stage-sized rect that shows the wall's surface.
public component WallScreen {
    Entity surface;
}

/// One quad of the wall in the world: its top-left corner and the corners right of and below it, its look.
public struct WallQuad {
    float4 at;
    float4 right;
    float4 down;
    float4 colour;
    float2 size;
    float radius;
    uint kind;
};

/// Where a tower stands (ui.spatial's UiPlane): its top-left corner in the world and scale, its axes, and the top-left
/// of its tree in laid space.
public struct WallPlane {
    float4 origin;
    float4 right;
    float4 down;
    float4 facing;
    float4 topLeft;
};

/// The wall draws into this, with a depth buffer; WallScreen shows it.
/// Holding it runs (x3).
const uint WallRun = 0u;
pool Buffer wallBinds[1] { type: Bind, rows: 24, file: "misc/ui_wall_binds" };

pool Surface wallView[1] { format: rgba16f, size: screen, depthStencil: true, life: one_frame };

uint wallHash(uint a, uint b, uint c)
{
    uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u ^ (c + 0x165667B1u) * 0xC2B2AE3Du;
    h ^= h >> 15u; h *= 0x2C1B3C6Du; h ^= h >> 12u; h *= 0x297A2D39u; h ^= h >> 15u;
    return h;
}

/// A whole number in [0, range), rolled from the seed, a thing and a salt.
uint wallRolled(uint thing, uint salt, uint range) { return wallHash(seed + 1u, thing, salt) % max(range, 1u); }

/// Whether tower `t` is thin (a third are: one to three children, 14 to 488 levels deep), its depth and its budget.
bool wallThin(uint t) { return wallRolled(t, 6u, 3u) == 0u; }
uint wallDeepestOf(uint t) { return wallThin(t) ? 14u + wallRolled(t, 7u, WallDeepest - 13u) : 3u + wallRolled(t, 7u, 6u); }
uint wallBudgetOf(uint t)
{
    return wallThin(t) ? wallDeepestOf(t) * 3u + wallRolled(t, 5u, WallMostTowerRows) : 12u + wallRolled(t, 5u, WallMostTowerRows - 12u);
}

/// How many children row `i` of tower `t` has, at `level`, with `next` rows taken: a container's children are the next
/// rows free, so a tower grows breadth first; the last row waiting always grows while there's budget.
uint wallKids(uint t, uint i, uint level, uint next)
{
    uint key = t * 4096u + i;
    bool thin = wallThin(t);
    uint budget = wallBudgetOf(t);
    bool room = next < budget && level < wallDeepestOf(t);
    bool box = room && (i == 0u || i + 1u == next || wallRolled(key, 8u, 100u) < (thin ? 30u : 45u));
    return box ? min(thin ? 1u + wallRolled(key, 9u, 3u) : 2u + wallRolled(key, 9u, 5u), budget - next) : 0u;
}

/// How many rows tower `t` grows to.
uint wallMeasure(uint t)
{
    uint next = 1u, levelEnd = 1u, level = 0u;
    for (uint i = 0u; i < next; i++) {
        if (i == levelEnd) { level++; levelEnd = next; }
        next += wallKids(t, i, level, next);
    }
    return next;
}

/// How many characters a caption shows at `clock` seconds: "T<tower>.<level> <seconds>.<tenths>", then a phrase of 14
/// typed into the room left, eight letters a second, and deleted again.
uint wallDigits(uint v) { uint d = 1u; for (uint p = v; p >= 10u; p /= 10u) d++; return d; }
uint wallCaptionChars(uint tower, uint level, float clock)
{
    uint tenths = uint(max(clock, 0.0) * 10.0) % 10000u;
    uint n = 1u + wallDigits(tower) + 1u + wallDigits(level) + 1u + wallDigits(tenths / 10u) + 2u;
    uint step = uint(max(clock, 0.0) * WallTypedPerSecond) % 28u;
    uint typed = step <= 14u ? step : 28u - step;
    return n + (typed > 0u ? typed + 1u : 0u);
}

/// Where caption `tower`.`level`'s timer started: every caption its own. Stopped with the breathing.
float wallClockOf(uint tower, uint level) { return (breathe > 0.0 ? time : 0.0) + float(wallRolled(tower * 64u + level, 3u, 6000u)) * 0.1; }

/// A caption's size at rest: its characters in the mono face, WallCaptionSize tall, with a little room round them.
float2 wallCaptionRest(uint chars) { return float2(float(chars) * WallCaptionSize * 0.6 + 6.0, WallCaptionSize * 1.3 + 4.0); }

float4 wallBoxColour(uint level)
{
    float k = frac(float(level) * 0.137);
    return float4(0.10 + 0.10 * k, 0.12 + 0.06 * k, 0.18 + 0.12 * k, 1.0);
}

// ── Growing the towers ──────────────────────────────────────────────────────────────────────────────────────────────

/// A thread a tower, until planted: how many rows it grows to.
system wall_measure
    when wall_plant.state[0] == 0u
    each t < WallMostTowers
{
    list uint towerRows[WallMostTowers];
    towerRows[t] = wallMeasure(t);
}

/// One thread. The first frame: how many towers fit in `items`, where each starts, and the root they stand in. Then
/// each frame: the next batch of towers to grow, up to `growth` rows.
system wall_plant
    after wall_measure
    once
{
    list uint state[8];                  // planted, towers, towers grown, root id + 1, rows, batch from, batch to, scene id + 1
    list uint towerStart[WallMostTowers];

    state[5] = 0u;
    state[6] = 0u;
    if (state[0] == 0u) {
        uint most = clamp(items, 2u, WallMostRows);
        uint total = 1u, towers = 0u;
        while (towers < WallMostTowers && total + wall_measure.towerRows[towers] <= most) {
            towerStart[towers] = total;
            total += wall_measure.towerRows[towers++];
        }
        let root = spawn;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            owner: 0u, paintRank: 0u, flags: 0u) to root;
        add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoWidth | UiAutoHeight, main: UiAlignStart,
            cross: UiAlignEnd, columns: 0u, padding: 0.0, spacing: WallTowerGap, rowSpacing: 0.0, skew: 0.0) to root;
        for (uint i = 0u; i < wallBinds.rows; i++) {
            Bind row = wallBinds[i];
            if (!bindWorks(row)) continue;
            let bind = spawn;
            add Bind(action: row.action, key: row.key, buttons: row.buttons, push: row.push, padButtons: row.padButtons, padAxis: row.padAxis) to bind;
        }
        let scene = spawn;
        add WallScene(eye: float4(0.0, -eyeHeight, 0.0, 0.0), lens: float4(pitch, 1.0, 1.0, 0.0)) to scene;
        add Target(wallView.claim()) to scene;
        let screen = spawn;
        add WallScreen(surface: wallView.claim()) to screen;
        add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to screen;
        add Target(FinalFrame) to screen;
        add DrawOrder(1u) to screen;
        state[7] = scene.id + 1u;
        state[0] = 1u;
        state[1] = towers;
        state[2] = 0u;
        state[3] = root.id + 1u;
        state[4] = total;
        return;
    }
    uint from = state[2], to = from, rows = 0u;
    while (to < state[1] && (rows == 0u || rows + wall_measure.towerRows[to] <= growth))
        rows += wall_measure.towerRows[to++];
    state[5] = from;
    state[6] = to;
    state[2] = to;
}

/// A thread a tower of this frame's batch: its rows spawned breadth first, each a container (row, column or grid) or a
/// leaf (a caption a third of the time, else a button, swatch, meter or toggle), under its parent at its rank.
system wall_grow
    after wall_plant
    each t < wall_plant.state[6]
{
    list uint ids[WallMostRows];         // each row's entity id, from its tower's start
    list uint2 placeOf[WallMostRows];    // each row's parent row in its tower, and its rank among its siblings

    if (t < wall_plant.state[5]) return;
    uint start = wall_plant.towerStart[t];
    uint rootId = wall_plant.state[3] - 1u;
    uint next = 1u, levelEnd = 1u, level = 0u;
    for (uint i = 0u; i < next; i++) {
        if (i == levelEnd) { level++; levelEnd = next; }
        uint key = t * 4096u + i;
        uint kids = wallKids(t, i, level, next);
        uint parent = i == 0u ? rootId : ids[start + placeOf[start + i].x];
        uint rank = i == 0u ? t : placeOf[start + i].y;

        let e = spawn;
        ids[start + i] = e.id;
        if (i == 0u) add child e to rootId at t;  // towers grow on many threads: each asks for its own place
        else add child e to parent;              // a tower's rows, one thread, breadth first: siblings in rank order
        if (kids > 0u) {
            uint shape = wallRolled(key, 16u, 5u) % 3u;
            float pad = 2.0 * float(1u << wallRolled(key, 13u, 3u)) + (wallRolled(key, 13u, 4u) == 3u ? 6.0 : 0.0);
            float gap = 2.0 * float(1u << wallRolled(key, 14u, 3u));
            uint cross = wallRolled(key, 12u, 4u);
            uint flags = UiIsContainer | UiAutoWidth | UiAutoHeight;
            if (shape == 0u) flags |= UiHorizontal;
            if (shape == 2u) flags |= UiGrids;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: rank, flags: 0u) to e;
            add UiContainer(flags: flags, main: wallRolled(key, 11u, 3u), cross: shape == 2u ? min(cross, UiAlignEnd) : cross,
                columns: shape == 2u ? 2u + wallRolled(key, 15u, 3u) : 0u, padding: pad, spacing: gap,
                rowSpacing: gap, skew: 0.0) to e;
            add WallLook(colour: wallBoxColour(level), radius: 4.0, tower: t) to e;
            add WallBox to e;
            for (uint c = 0u; c < kids; c++) placeOf[start + next + c] = uint2(i, c);
        } else {
            uint r = wallRolled(key, 10u, 20u);
            uint leaf = r < 7u ? 0u : 1u + (r - 7u) % 4u;   // caption, button, swatch, meter, toggle
            float2 rest = leaf == 1u ? float2(96.0, 40.0) : leaf == 2u ? float2(48.0, 48.0) : leaf == 3u ? float2(120.0, 22.0) : float2(64.0, 32.0);
            if (leaf == 0u) {
                rest = wallCaptionRest(wallCaptionChars(t, level, 0.0));
                add WallLook(colour: float4(0.78, 0.82, 0.92, 1.0), radius: 2.0, tower: t) to e;
                add WallCaption to e;
            } else if (leaf == 1u) {
                add WallLook(colour: float4(0.25, 0.45, 0.90, 1.0), radius: 6.0, tower: t) to e;
                add WallButton to e;
            } else if (leaf == 2u) {
                float h = float(wallRolled(key, 17u, 360u)) / 360.0;
                add WallLook(colour: float4(0.5 + 0.5 * cos(6.2831853 * (h + float3(0.0, 0.33, 0.67))), 1.0), radius: 24.0, tower: t) to e;
                add WallSwatch to e;
            } else if (leaf == 3u) {
                add WallLook(colour: float4(0.30, 0.80, 0.45, 1.0), radius: 3.0, tower: t) to e;
                add WallMeter to e;
            } else {
                add WallLook(colour: float4(0.95, 0.60, 0.20, 1.0), radius: 10.0, tower: t) to e;
                add WallToggle to e;
            }
            add UiNode(box: uiCentred(rest), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                owner: 0u, paintRank: rank, flags: 0u) to e;
            add WallLeaf(rest: rest, tower: t, level: level) to e;
        }
        next += kids;
    }
}

// ── Every frame ─────────────────────────────────────────────────────────────────────────────────────────────────────

/// Every caption's words this frame, its timer and typing, and so its size at rest.
system wall_captions
    after wall_grow
    each entity e (inout WallLeaf leaf) with WallCaption
{
    leaf.rest = wallCaptionRest(wallCaptionChars(leaf.tower, leaf.level, wallClockOf(leaf.tower, leaf.level)));
}

/// Every leaf breathes: its box is its size at rest, a little bigger or smaller.
system wall_breathe
    after wall_captions
    each entity e (inout UiNode n, in WallLeaf leaf)
{
    float phase = frac(float(e.id) * 0.6180339) * 6.2831853;
    float k = 1.0 + breathe * sin(time * breathRate * 6.2831853 + phase);
    n.box = uiCentred(leaf.rest * k);
}


/// The wall's left end at x 0, standing on the floor (y 0; y is down, and the wall's plane is z 0).
system wall_view
    after wall_breathe
    once
{
    uint root = wall_plant.state[3];
    if (root == 0u || !has<UiNode>(root - 1u)) return;
    float2 size = at<UiLaid>(root - 1u)->requested;
    at<UiNode>(root - 1u)->position = float2(size.x * 0.5, -size.y * 0.5);
}

// ── The wall in 3D ──────────────────────────────────────────────────────────────────────────────────────────────────

/// A plane centred at `centre`, facing `faces` with its down along `down`, for a tree `size` big at `scale`.
WallPlane wallPlaneOf(float3 centre, float3 faces, float3 down, float2 size, float scale, float2 topLeft)
{
    float2 standing = size * scale;
    float3 right = cross(faces, down);
    WallPlane p;
    p.origin = float4(centre - right * standing.x * 0.5 - down * standing.y * 0.5, scale);
    p.right = float4(right, 0.0);
    p.down = float4(down, 0.0);
    p.facing = float4(faces, 0.0);
    p.topLeft = float4(topLeft, 0.0, 0.0);
    return p;
}

/// Laid point `at`, `outBy` out of the plane, in the world.
float3 wallToWorld(WallPlane p, float2 at, float outBy)
{
    float2 local = (at - p.topLeft.xy) * p.origin.w;
    return p.origin.xyz + p.right.xyz * local.x + p.down.xyz * local.y + p.facing.xyz * outBy;
}

/// A world point in clip space, seen through `s`: turned by its yaw, tipped by its pitch (x right, y down, z ahead).
float4 wallClip(WallScene s, float3 p)
{
    float3 d = p - s.eye.xyz;
    float cy = cos(s.eye.w), sy = sin(s.eye.w);
    float3 v = float3(d.x * cy - d.z * sy, d.y, d.x * sy + d.z * cy);
    float cp = cos(s.lens.x), sp = sin(s.lens.x);
    v = float3(v.x, v.y * cp - v.z * sp, v.y * sp + v.z * cp);
    const float near = 10.0, far = 2000000.0;
    return float4(v.x * s.lens.y / s.lens.z, -v.y * s.lens.y, (v.z - near) * far / (far - near), v.z);
}

/// Whether a parallelogram (corner `at`, edges `right`, `down`) may be in view: not wholly behind the eye, and when
/// wholly in front, on screen. The rasterizer clips what is partly behind.
bool wallSees(WallScene s, float3 at, float3 right, float3 down)
{
    float2 lo = float2(1e9, 1e9), hi = float2(-1e9, -1e9);
    uint behind = 0u;
    for (uint k = 0u; k < 4u; k++) {
        float4 c = wallClip(s, at + right * float(k & 1u) + down * float(k >> 1u));
        if (c.w < 10.0) { behind++; continue; }
        lo = min(lo, c.xy / c.w);
        hi = max(hi, c.xy / c.w);
    }
    if (behind == 4u) return false;
    if (behind > 0u) return true;
    return hi.x > -1.0 && lo.x < 1.0 && hi.y > -1.0 && lo.y < 1.0 && any(hi - lo > float2(0.0005, 0.0005));
}

/// A wall node's rect as laid out this frame.
float4 wallRect(UiLaid l, UiLaidWorld lw)
{
    float4 b = uiUnpackWorld(lw).place.bounds(l.box);
    return float4(b.xy, b.zw - b.xy);
}

/// The eye starts in the middle of the plaza; the stick walks (WASD, a pad's left stick; Shift or the left shoulder
/// runs), the second stick turns and looks (the arrows, the right stick). The binds: Assets/ShaderData/misc/ui_wall_binds.xsd.
system wall_walk
    after wall_view, input_actions
    once
{
    uint scene = wall_plant.state[7];
    if (scene == 0u) return;
    float4 walk = float4(0.0, 0.0, 0.0, 0.0);   // strafe, forward, turn, look
    uint input = input_ingest.state[0];
    if (input != 0u && has<Actions>(input - 1u)) {
        Actions a = get<Actions>(input - 1u);
        float run = actionHeld(a, WallRun) ? 3.0 : 1.0;
        walk = float4(actionStick(a) * float2(run, -run), actionStick2(a));
    }
    WallScene* s = at<WallScene>(scene - 1u);
    float yaw = s->eye.w + walk.z * 1.6 * dt;
    float tip = clamp(s->lens.x + walk.w * 1.2 * dt, -1.45, 1.45);
    float3 ahead = float3(sin(yaw), 0.0, cos(yaw));
    float3 right = float3(cos(yaw), 0.0, -sin(yaw));
    float3 at = s->eye.xyz + (right * walk.x + ahead * walk.y) * cameraPace * dt;
    s->eye = float4(at.x, -eyeHeight, at.z, yaw);
    s->lens = float4(tip, 1.0 / tan(cameraFov * 0.5), 1920.0 / 1080.0, 0.0);
}

/// A thread a tower: where it stands (plaza.xs). Its slot's middle along an Archimedean spiral round the middle; six in
/// ten upright on the floor facing in, two hung overhead tipped down at the middle, two flat on the floor; shrunk to fit
/// its slot when wider.
system wall3d_towers
    after wall_walk
    each t < wall_plant.state[1]
{
    list WallPlane planes[WallMostTowers];
    planes[t].origin = float4(0.0, 0.0, 0.0, 0.0);
    uint top = wall_grow.ids[wall_plant.towerStart[t]];
    if (!has<UiLaidWorld>(top)) return;
    float4 rect = wallRect(get<UiLaid>(top), get<UiLaidWorld>(top));
    float2 size = rect.zw;
    float scale = min(1.0, WallSlot * 0.85 / max(size.x, 1.0));
    float2 standing = size * scale;

    float b = WallRingGap / 6.2831853, along = (float(t) + 0.5) * WallSlot;
    float turned = (-WallInner + sqrt(WallInner * WallInner + 2.0 * b * along)) / b;
    float r = WallInner + b * turned;
    float3 at = float3(cos(turned) * r, 0.0, sin(turned) * r);
    float3 inward = float3(-cos(turned), 0.0, -sin(turned));
    float3 up = float3(0.0, 1.0, 0.0);

    uint how = wallRolled(t, 20u, 10u);
    if (how < 6u) {
        planes[t] = wallPlaneOf(at - float3(0.0, standing.y * 0.5, 0.0), inward, up, size, scale, rect.xy);
    } else if (how < 8u) {
        float tip = 0.3 + 0.35 * float(wallRolled(t, 21u, 1000u)) / 1000.0;
        float3 middle = at - float3(0.0, 700.0 + float(wallRolled(t, 22u, 900u)) + standing.y * 0.5, 0.0);
        float c = cos(tip), s = sin(tip);
        planes[t] = wallPlaneOf(middle, inward * c + up * s, up * c - inward * s, size, scale, rect.xy);
    } else {
        planes[t] = wallPlaneOf(at - float3(0.0, 1.0, 0.0), float3(0.0, -1.0, 0.0), inward, size, scale, rect.xy);
    }
}

/// One thread: this frame's mesh, room for WallMostQuads, the floor first.
system wall3d_mesh
    after wall3d_towers
    once
{
    list uint shown[4];                  // quads filed, quads in view
    uint scene = wall_plant.state[7];
    if (scene == 0u) return;
    shown[0] = 1u;
    FrameSlice<WallQuad> quads = frameArena.alloc<WallQuad>(WallMostQuads);
    WallQuad floor;
    floor.at = float4(-200000.0, 0.0, -200000.0, 0.0);
    floor.right = float4(400000.0, 0.0, 0.0, 0.0);
    floor.down = float4(0.0, 0.0, 400000.0, 0.0);
    floor.colour = float4(0.05, 0.055, 0.07, 1.0);
    floor.size = float2(400000.0, 400000.0);
    floor.radius = 0.0;
    floor.kind = 1u;
    quads[0] = floor;
    Entity s = entityOf(scene - 1u);
    add DynamicMesh(quads) to s;
}

/// A thread a node: in view, its quad into the mesh, `rise` a level out of its tower.
system wall3d_fill
    after wall3d_mesh
    each entity e (in UiLaid l, in UiLaidWorld lw, in WallLook look, in UiOrder o)
{
    uint scene = wall_plant.state[7];
    if (scene == 0u || !has<DynamicMesh>(scene - 1u)) return;
    WallPlane plane = wall3d_towers.planes[look.tower];
    if (plane.origin.w <= 0.0) return;
    float4 rect = wallRect(l, lw);
    float outBy = float(o.depth) * max(rise, 0.25);
    float3 at = wallToWorld(plane, rect.xy, outBy);
    float3 right = plane.right.xyz * rect.z * plane.origin.w;
    float3 down = plane.down.xyz * rect.w * plane.origin.w;
    if (!wallSees(get<WallScene>(scene - 1u), at, right, down)) return;
    uint slot;
    InterlockedAdd(wall3d_mesh.shown[0], 1u, slot);
    if (slot >= WallMostQuads) return;
    WallQuad q;
    q.at = float4(at, 0.0);
    q.right = float4(right, 0.0);
    q.down = float4(down, 0.0);
    q.colour = look.colour;
    q.size = rect.zw;
    q.radius = look.radius;
    q.kind = 0u;
    DynamicMesh* mesh = at<DynamicMesh>(scene - 1u);
    ((WallQuad*)mesh->base)[slot] = q;
}

/// One thread: the mesh draws as many quads as were filed.
system wall3d_count
    after wall3d_fill
    once
{
    uint scene = wall_plant.state[7];
    if (scene == 0u || !has<DynamicMesh>(scene - 1u)) return;
    wall3d_mesh.shown[1] = wall3d_mesh.shown[0];
    at<DynamicMesh>(scene - 1u)->count = min(wall3d_mesh.shown[0], WallMostQuads);
}

/// Doll 2: a quad's corners in the world, through the eye.
system wall3d_corners
    each corner c < 6 of WallQuad q of entity e (in WallScene s)
{
    static const float2 quadUv[6] = {
        float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
        float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
    };
    float2 uv = quadUv[c.index % 6u];
    float3 p = q.at.xyz + q.right.xyz * uv.x + q.down.xyz * uv.y;
    c.place(wallClip(s, p), uv, (uv - float2(0.5, 0.5)) * q.size, q.size, p, normalize(cross(q.down.xyz, q.right.xyz)));
}

// Doll 3: the wall's quads, opaque and depth tested. A row is a rounded rect, cut at its corners (what is behind shows
// through the cut) and a little darker towards its foot, with a light rim; the floor is a grid fading into the distance.
[Opaque]
system wall3d_look
    each fragment px of entity e (in WallScene s, in DynamicMesh mesh)
{
    WallQuad q = mesh.at<WallQuad>(px.primId);
    float4 colour;
    if (q.kind == 1u) {
        float2 cell = abs(frac(px.worldPos.xz / 400.0 + 0.5) - 0.5) * 400.0;
        float lineW = max(fwidth(px.worldPos.x), fwidth(px.worldPos.z)) * 1.5 + 1.0;
        float line = 1.0 - saturate(min(cell.x, cell.y) / lineW);
        float far = saturate(length(px.worldPos.xz - s.eye.xz) / 60000.0);
        colour = float4(lerp(q.colour.rgb + line * float3(0.10, 0.12, 0.16), float3(0.02, 0.02, 0.03), far), 1.0);
    } else {
        float2 inner = px.rectSize * 0.5 - float2(q.radius, q.radius);
        float2 d2 = abs(px.local) - inner;
        float d = length(max(d2, float2(0.0, 0.0))) + min(max(d2.x, d2.y), 0.0) - q.radius;
        if (d > 0.0) discard;
        float rim = 1.0 - saturate(-d / max(fwidth(d) * 1.5, 1e-4));
        colour = float4(q.colour.rgb * (1.0 - 0.15 * px.uv.y) + rim * 0.18, 1.0);
    }
    merge colour into e.target;
}

// The wall's surface on the stage.
system wall3d_show
    each fragment px of entity e (in WallScreen w)
{
    merge sampleSurface(w.surface, px.screenUv) into e.target;
}
