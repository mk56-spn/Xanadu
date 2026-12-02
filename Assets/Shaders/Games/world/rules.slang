// You, one thread a frame: walking the land and whatever is built on it, climbing what isn't too steep, swimming the
// river, and the clock.
//
// Click the view to take the mouse (Escape lets go): the mouse looks, WASD walk, Shift runs, Space jumps (and swims
// up), left button fires. With the mouse free, right-drag or the arrows look. Hold T to run the clock on.

static const float Height = 56;
static const float EyeHeight = 48;
static const float Half = 14;
static const float Steepest = 1.25;                 // the steepest ground you walk up: rise over run

struct Player
{
    float3 at;              // feet
    float yaw;
    float3 velocity;
    float pitch;
    float2 cursor;          // last frame's pointer
    float cooldown;
    float health;
    uint frags;
    uint deaths;
    uint grounded;
    uint started;
    float hurt;             // 1 when hit, fading
    uint nextShot;
    uint nextFlash;
    uint rolls;
    float clock;            // hours the clock was turned on by T or the menu
    uint engaged;           // 1 once you've taken the mouse
    uint swimming;
    float bob;              // the walk's step, for the view's sway
};

Stored<Player> player;
[Reported] Stored<PointerHold> hold;
[Screen(1920, 1080)] List<Screen> view;

/// The player's eye on a box `box` pixels in size.
Eye eyeOn(float2 box)
{
    Player p = player;
    float sway = p.grounded != 0 ? sin(p.bob) * 1.6 : 0;
    return Eye(p.at - float3(0, EyeHeight + sway, 0), p.yaw, p.pitch, Eye.lens(box.y, 1.2));
}

float3 middleOf(Player p) => p.at - float3(0, Height * 0.5, 0);

float roll(inout Player p) => random(float3(float(p.rolls++), time, 7.31));

/// Where to start, for looking round: -1 the town square; a place's number to stand back from it looking at it;
/// 11 below the great falls; 12 and on the bridges; 30 the top of the watchtower; 31 before the church.
[Default(-1)] uniform int viewFrom;

/// Where you stand to look up at the great falls.
float2 fallsLookout() => float2(FallX + 520, riverZ(FallX + 520) + 260);

/// Where you stand to look at bridge `b`: down on the bank a little way downstream.
float2 bridgeLookout(Bridge b)
{
    float x = b.at.x + 420;
    return float2(x, riverZ(x) + riverHalf(x) + 90);
}

/// Where you stand to look at the church: out past its front corner, the spire over the nave.
float2 churchLookout()
{
    House h = houses[plan.church];
    float out = h.at.y > sites[Town].at.y ? 1 : -1;
    return h.at + float2((h.door == 0 ? -1 : 1) * (h.extent.x - 60), out * (h.extent.y + 255));
}

/// Whether `xz` is within `r` of anywhere the menu or `viewFrom` stands you, so nothing grows in your face there.
bool nearLookout(float2 xz, float r)
{
    if (distance(xz, fallsLookout()) < r || (plan.church < plan.houses && distance(xz, churchLookout()) < r))
        return true;
    for (uint k = 0; k < Sites; k++)
        if (distance(xz, standpoint(k)) < r)
            return true;
    for (uint k = 0; k < plan.bridges; k++)
        if (distance(xz, bridgeLookout(bridges[k])) < r)
            return true;
    return false;
}

/// Where you stand to look at place `k`: back from it toward the town, clear of its trees.
float2 standpoint(uint k)
{
    Place s = sites[k];
    float2 back = normalize(sites[Town].at - s.at + float2(0.1, 0.3));
    float2 best = s.at + back * (s.radius + 260);
    float bestScore = 1e9;
    // Of eight ways round it, the one standing most level with it on open, even ground.
    for (uint d = 0; d < 8; d++)
    {
        float2 way = rotate(back, float(d) * TAU / 8);
        float2 at = s.at + way * (s.radius + 260);
        float score = abs(altitudeAt(at) - s.alt) + roughness(at, 60) * 2 + float(d) * 6 + (fromRiver(at) < 80 ? 1e4 : 0);
        if (score < bestScore)
        {
            bestScore = score;
            best = at;
        }
    }
    return best;
}

/// Where you start: the town square facing the castle, or wherever `viewFrom` says (32: a field's haystacks).
void respawn(inout Player p)
{
    Place town = sites[Town];
    float2 at = town.at + float2(-120, -160);
    float2 look = sites[Castle].at;
    if (viewFrom >= 0 && viewFrom < int(Sites))
    {
        at = standpoint(uint(viewFrom));
        look = sites[viewFrom].at;
    }
    else if (viewFrom > int(Sites) && uint(viewFrom - int(Sites)) <= plan.bridges)
    {
        // A bridge, from down on the bank a little way downstream.
        Bridge b = bridges[uint(viewFrom - int(Sites)) - 1];
        at = bridgeLookout(b);
        look = b.at;
    }
    else if (viewFrom == int(Sites))
    {
        at = fallsLookout();
        look = float2(FallX, riverZ(FallX));
    }
    p.health = 100;
    p.at = float3(at.x, min(groundY(at), -surfaceAt(at)) - 2, at.y);
    if (viewFrom == 30)
    {
        // On the watchtower's roof, looking out over the valley to the town.
        Place tower = sites[Tower];
        at = tower.at + normalize(town.at - tower.at) * 40;
        look = town.at;
        p.at = float3(at.x, -(tower.alt + 562), at.y);
    }
    if (viewFrom == 31 && plan.church < plan.houses)
    {
        // Out in front of the church, its door and the spire behind.
        House h = houses[plan.church];
        at = churchLookout();
        look = h.at + float2(0, -20);
        p.at = float3(at.x, groundY(at) - 2, at.y);
    }
    if (viewFrom == 32)
    {
        // Up over a field, looking down on its haystacks: a stubble field's if there is one, the crop is tall.
        uint best = Stacks;
        for (uint k = 0; k < Stacks; k++)
        {
            float size;
            stackAt(k, size);
            if (size > 0 && (best == Stacks || fields[k / StacksEach].crop == Stubble && fields[best / StacksEach].crop != Stubble))
                best = k;
        }
        if (best < Stacks)
        {
            float size;
            look = stackAt(best, size).xy;
            at = look + float2(150, 110);
            p.at = float3(at.x, groundY(at) - 140, at.y);
        }
    }
    p.velocity = float3(0);
    float2 to = look - at;
    p.yaw = atan2(to.x, to.y);
    p.pitch = viewFrom == 30 ? 0.12 : viewFrom == 31 ? 0.1 : viewFrom == 32 ? 0.45 : -0.05;
}

/// The body's box with its feet at `at`.
bool bodyHits(float3 at) => overlaps(at - float3(Half, Height, Half), at + float3(Half, -1, Half));

/// Moves the feet by `step` along the ground, stepping up stairs and slopes no steeper than `Steepest`.
float3 slide(float3 at, float3 step, bool grounded, out bool blocked)
{
    float3 to = at + step;
    float run = length(step.xz);
    float ground = groundY(to.xz);
    float rise = at.y - ground;
    blocked = false;
    // Too steep a slope to walk up (going down is always fine).
    if (grounded && rise > run * Steepest + 1.5 && to.y > ground - 1)
    {
        blocked = true;
        return at;
    }
    // Keep to the ground going up or down it, unless something built is underfoot.
    if (grounded && (to.y > ground || (ground - to.y < run * 1.6 + 2 && !overlaps(to - float3(Half - 1, -1, Half - 1), to + float3(Half - 1, 4, Half - 1)))))
        to.y = ground;
    if (!bodyHits(to))
        return to;
    // A stair: step up onto it if the head is clear.
    float3 up = to - float3(0, 26, 0);
    if (grounded && !bodyHits(up))
        return up;
    blocked = true;
    return at;
}

void walk(inout Player p, bool menuActive)
{
    if (!menuActive && !view[0].over(menuRect(MenuPill)) && view[0].grabbed(Rect(float2(0), view[0].size)))
        hold.take();
    float2 moved = cursor.captured ? cursor.moved : (!menuActive && cursor.held(buttons.right) && !cursor.pressed(buttons.right)) ? cursor.at - p.cursor : float2(0);
    p.yaw += moved.x * 0.0025;
    p.pitch += moved.y * 0.0025;
    p.cursor = cursor.at;
    p.yaw += ((keyboard.held(KeyCode.Right) ? 1 : 0) - (keyboard.held(KeyCode.Left) ? 1 : 0)) * 2.4 * dt;
    p.pitch += ((keyboard.held(KeyCode.Down) ? 1 : 0) - (keyboard.held(KeyCode.Up) ? 1 : 0)) * 1.6 * dt;
    p.pitch = clamp(p.pitch, -1.45, 1.45);

    Eye eye = eyeOn(float2(1));
    float ahead = (keyboard.held(KeyCode.W) ? 1 : 0) - (keyboard.held(KeyCode.S) ? 1 : 0);
    float side = (keyboard.held(KeyCode.D) ? 1 : 0) - (keyboard.held(KeyCode.A) ? 1 : 0);
    float3 wish = eye.forward * ahead + eye.right * side;
    float speed = keyboard.shift ? 640 : 300;
    if (p.swimming != 0)
        speed = 150;
    wish = dot(wish, wish) > 0 ? normalize(wish) * speed : float3(0);
    float grip = p.grounded != 0 ? 12 : p.swimming != 0 ? 4 : 1.5;
    p.velocity.xz = lerp(p.velocity.xz, wish.xz, 1 - exp(-grip * dt));
    if (p.grounded != 0)
        p.bob += length(p.velocity.xz) * dt * 0.055;

    // In water past the waist you float and swim; Space swims up.
    float surface = -waterLevel(p.at.xz);
    float deep = p.at.y - surface;
    p.swimming = deep > 30 ? 1u : 0u;
    if (p.swimming != 0)
    {
        float wanted = keyboard.held(KeyCode.Space) ? -260 : (deep - 40) * -6;
        p.velocity.y = lerp(p.velocity.y, wanted, 1 - exp(-5 * dt));
    }
    else
    {
        if (p.grounded != 0 && keyboard.held(KeyCode.Space))
            p.velocity.y = -470;
        p.velocity.y = min(p.velocity.y + 1500 * dt, 1400);
    }

    bool blocked;
    p.at = slide(p.at, float3(p.velocity.x * dt, 0, 0), p.grounded != 0, blocked);
    if (blocked)
        p.velocity.x = 0;
    p.at = slide(p.at, float3(0, 0, p.velocity.z * dt), p.grounded != 0, blocked);
    if (blocked)
        p.velocity.z = 0;

    float3 to = p.at + float3(0, p.velocity.y * dt, 0);
    float3 lo = to - float3(Half, Height, Half), hi = to + float3(Half, 0, Half);
    if (overlaps(lo, hi))
    {
        to.y = p.velocity.y > 0 ? landing(lo, hi) : bump(lo, hi) + Height;
        p.velocity.y = 0;
    }
    float ground = groundY(to.xz);
    bool onLand = to.y >= ground - 0.5;
    if (onLand)
    {
        to.y = ground;
        p.velocity.y = min(p.velocity.y, 0);
    }
    p.at = to;
    p.at.xz = clamp(p.at.xz, -WorldHalf + 200, WorldHalf - 200);
    p.grounded = onLand || overlaps(p.at - float3(Half - 1, -1, Half - 1), p.at + float3(Half - 1, 1.5, Half - 1)) ? 1 : 0;
}

[Pass(1, groups: 1)]
void play(uint i)
{
    Player p = player;
    if (p.started == 0)
    {
        p.started = 1;
        p.cursor = cursor.at;
        respawn(p);
    }
    dt = min(dt, 0.05);
    if (cursor.captured)
        p.engaged = 1;
    bool menuActive = handleMenu(p);
    // T runs the clock on: an hour every half second.
    if (!menuActive && keyboard.held(KeyCode.T))
        p.clock += dt * 2;
    walk(p, menuActive);
    playFight(p, menuActive);
    p.hurt = max(p.hurt - dt * 2, 0);
    if (p.health <= 0 || p.at.y > 2000)
    {
        p.deaths += 1;
        p.frags = 0;
        respawn(p);
    }
    player = p;
}
