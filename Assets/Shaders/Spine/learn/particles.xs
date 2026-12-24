module learn.particles;
using engine.input as input;
using engine.particles as particles;
using engine.touch as touch;
using engine.place as place;
using engine.text as text;

// engine.particles. Left: a fire and its smoke, calculated: they take no memory. The trail follows the pointer and a click
// throws sparks; until the pointer first moves, both go by themselves. Right: chips and embers, which are entities, rain onto
// shapes. Chips bounce and embers stick. Once there are 50,000 the oldest make way, and the count at the top says so.

const float FireX = 420;
const float FireY = 900;
const uint ChipsPerSecond = 4500;
const uint EmbersPerSecond = 1500;

tag Tally;
tag Follower;

prefab Screen { FillsTarget; DrawOrder(0); }
prefab Readout : text.TextLine { Tally; DrawRect(float4(40, 20, 1840, 48)); DrawOrder(9); }
prefab Solid { place.Position; touch.Shape; DrawRect; DrawOrder(2); }

prefab Smoke : particles.Stream {
    particles.Emitter(rate: 45);
    particles.Launch(life: float2(3, 5), speed: float2(60, 130), spread: 0.35, area: float3(45, 10, 0));
    particles.Motion(gravity: float3(12, -50, 0), drag: 0.4, sway: 60, swayWidth: 420);
    particles.Appearance(startColour: float4(0.3, 0.3, 0.33, 0.35), endColour: float4(0.12, 0.13, 0.16, 0), startSize: 60, endSize: 300, fadeIn: 0.15);
    DrawOrder(3);
}
prefab Fire : particles.Stream {
    particles.OwnLook;
    particles.Emitter(rate: 260);
    particles.Launch(life: float2(0.5, 1.2), speed: float2(40, 200), spread: 0.3, area: float3(65, 6, 0));
    particles.Motion(gravity: float3(0, -260, 0), drag: 0.8, sway: 26, swayWidth: 220);
    particles.Appearance(startColour: float4(1, 1, 1, 0.3), endColour: float4(1, 1, 1, 0), startSize: 100, endSize: 36, sizeSpread: 0.5, fadeIn: 0.1, add: 1);
    DrawOrder(4);
}
prefab Trail : particles.Stream {
    Follower;
    particles.Emitter(rate: 900);
    particles.Launch(life: float2(0.4, 0.9), speed: float2(0, 26));
    particles.Appearance(startColour: float4(0.35, 0.75, 1, 0.8), endColour: float4(0.4, 0.2, 1, 0), startSize: 20, endSize: 3, add: 1);
    DrawOrder(5);
}
prefab Sparks : particles.Burst {
    particles.Emitter(count: 700);
    particles.Launch(life: float2(0.5, 1.6), speed: float2(60, 900));
    particles.Motion(gravity: float3(0, 700, 0), drag: 1.6);
    particles.Appearance(startColour: float4(1, 0.85, 0.5, 1), endColour: float4(1, 0.25, 0.05, 0), startSize: 11, endSize: 4, sizeSpread: 0.6, add: 1);
    DrawOrder(6);
}
prefab Chips : particles.WorldParticles {
    particles.OwnLook;
    particles.Collision(bounce: 0.35, friction: 0.2);
    particles.Launch(life: float2(14, 18), speed: float2(0, 60), area: float3(420, 20, 0));
    particles.Motion(gravity: float3(0, 900, 0), drag: 0.1);
    particles.Appearance(endColour: float4(1, 1, 1, 1), startSize: 9, endSize: 9, sizeSpread: 0.5);
    DrawOrder(7);
}
prefab Embers : particles.WorldParticles {
    particles.Collision(sticks: 1);
    particles.Launch(life: float2(2, 6), speed: float2(0, 60), area: float3(420, 20, 0));
    particles.Motion(gravity: float3(0, 500, 0), drag: 0.5);
    particles.Appearance(startColour: float4(1, 0.6, 0.2, 1), endColour: float4(1, 0.1, 0, 0), startSize: 12, endSize: 7, sizeSpread: 0.4, add: 1);
    DrawOrder(8);
}

singleton Background : Screen { }
singleton Chip : Chips { }
singleton Ember : Embers { }
singleton Play { float chipsOwed; float embersOwed; uint pointed; float2 pointer; float nextSparks = 0.4; }

void Start()
{
    cmd.Spawn(Readout);
    cmd.Spawn(Smoke, place.Position(float3(float2(FireX, FireY - 70), 0)));
    cmd.Spawn(Fire, place.Position(float3(float2(FireX, FireY), 0)));
    cmd.Spawn(Trail, place.Position(float3(pathAt(0), 0)));
    spawnSolid(float2(1370, 1050), float2(480, 20), 0);
    spawnSolid(float2(900, 880), float2(14, 190), 0);
    spawnSolid(float2(1840, 880), float2(14, 190), 0);
    spawnSolid(float2(1150, 420), float2(0, 0), 70);
    spawnSolid(float2(1590, 420), float2(0, 0), 70);
    spawnSolid(float2(1370, 600), float2(150, 14), 10);
    spawnSolid(float2(1080, 760), float2(40, 40), 0);
    spawnSolid(float2(1660, 760), float2(40, 40), 0);
}

void FixedStep()
{
    FindPointer();
    MoveFollower();
    ThrowSparks();
    RainParticles();
    particles.Update();
}

void Frame()
{
    WriteTally();
    text.Layout();
}

void spawnSolid(float2 at, float2 half, float radius)
{
    float2 reach = half + radius;
    cmd.Spawn(Solid, touch.Shape(half: float3(half, 0), radius: radius, touches: 0), place.Position(float3(at, 0)), DrawRect(float4(at - reach, reach * 2)));
}

/// Where the trail goes until the pointer moves.
float2 pathAt(float t) { return float2(430 + 330 * sin(t * 2.3), 330 + 190 * sin(t * 3.7 + 1)); }

void FindPointer()
{
    if (any(input.Pointer.moved != 0)) Play.pointed = 1;
    Play.pointer = Play.pointed != 0 ? input.Pointer.position : pathAt(gameTime);
}

void MoveFollower(ref place.Position p, Follower) { p.position = float3(Play.pointer, 0); }

void ThrowSparks()
{
    float2 at = Play.pointer;
    if (Play.pointed == 0) {
        if (gameTime < Play.nextSparks) return;
        Play.nextSparks = gameTime + 0.9;
        at = float2(200 + 460 * frac(gameTime * 0.77), 200 + 250 * frac(gameTime * 0.41));
    }
    else if ((input.Pointer.pressed & 1) == 0) return;
    cmd.Spawn(Sparks, place.Position(float3(at, 0)));
}

void RainParticles()
{
    Play.chipsOwed += ChipsPerSecond * dt;
    Play.embersOwed += EmbersPerSecond * dt;
    uint chips = uint(Play.chipsOwed), embers = uint(Play.embersOwed);
    Play.chipsOwed -= chips;
    Play.embersOwed -= embers;
    float hue = gameTime * 0.7;
    float4 colour = float4(0.55 + 0.4 * sin(float3(hue, hue + 2.1, hue + 4.2)), 1);
    if (chips > 0) particles.throwParticles(Chip, float3(1370, 130, 0), float3(0, 0, 0), chips, colour);
    if (embers > 0) particles.throwParticles(Ember, float3(1370, 130, 0), float3(0, 0, 0), embers);
}

void WriteTally(ref text.Text t, Tally)
{
    text.textClear(t);
    text.textAdd(t, "WORLD PARTICLES ");
    text.textAdd(t, particles.World.count);
    text.textAdd(t, " OF ");
    text.textAdd(t, particles.WorldParticleCap);
    text.textAdd(t, "   REPLACED ");
    text.textAdd(t, particles.World.replaced);
}

colour BackgroundLook(Background, Pixel px) { return float4(0.03, 0.035, 0.055, 1); }

colour SolidLook(in touch.Shape s, Solid, Pixel px)
{
    float2 q = abs(px.local) - s.half.xy;
    float distance = length(max(q, float2(0))) + min(max(q.x, q.y), 0) - s.radius;
    return float4(float3(0.2, 0.24, 0.32) * (distance > -2.5 ? 1.5 : 1), saturate(0.5 - distance));
}

/// A flame goes from yellow through orange to red, and its edge is ragged.
[Blend(Premultiplied)]
colour FireLook(DynamicMesh, particles.Particle, Fire, Pixel px)
{
    particles.DrawnParticle p = particles.drawnParticle(px.worldPos, px.normal);
    float2 from = px.uv * 2 - 1;
    float cover = saturate(1 - dot(from, from) * (1.4 + 0.4 * sin(atan2(from.y, from.x) * 3 + p.chance * 40)));
    float3 hot = lerp(float3(1, 0.75, 0.25), float3(0.9, 0.12, 0.02), saturate(p.age * 1.4));
    return p.colour * float4(hot, 1) * cover;
}

[Blend(Premultiplied)]
colour ChipLook(DynamicMesh, particles.Particle, Chips, Pixel px)
{
    particles.DrawnParticle p = particles.drawnParticle(px.worldPos, px.normal);
    float2 edge = abs(px.uv - 0.5) * float2(1, 1.7);
    return max(edge.x, edge.y) < 0.42 ? p.colour * float4(float3(0.6 + 0.4 * p.chance), 1) : float4(0, 0, 0, 0);
}
