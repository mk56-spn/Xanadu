module new_project.frame;
using engine.input;
using engine.anim as anim;
using new_project.character;

// The winged character of Xanadu-Legacy as she moved on 1 January 2025: one key (D, or Space) hits the note she touches,
// and the note's arrow sets one axis of her speed and leaves the other alone. Nothing slows her sideways. R restarts.

// Her numbers, from Rendering/RenderCharacter.cs and ECSComponents/NoteEcs.cs at 35a4b77.
const float SideSpeed = 750;
const float UpSpeed = 1200;
const float DownSpeed = 1500;
const float Gravity = 1960;
const float MaxFall = 980;
const float HitWindow = 0.3;
const float2 HalfSize = float2(31, 64);
const float NoteRadius = 32;
const float CameraZoom = 1.5;
const float CameraPull = 3;

// The course. A note is its position, its time and its direction (0 left, 1 up, 2 right, 3 down); a block is x, y, width, height.
const uint NoteCount = 16;
const uint BlockCount = 3;
const float CourseEnd = 14.5;
const float FallLimit = 2200;

float4 noteAt(uint i)
{
    static const float4 notes[16] = {
        float4(0, 121, 1.5, 2), float4(562, 121, 2.25, 1), float4(1124, -228, 3.0, 1),
        float4(1499, -583, 3.5, 0), float4(936, -215, 4.25, 2), float4(1311, 275, 4.75, 3),
        float4(2436, 668, 6.25, 1), float4(2811, 313, 6.75, 0), float4(2436, 448, 7.25, 1),
        float4(1874, 99, 8.0, 2), float4(2249, 460, 8.5, 1), float4(2812, 111, 9.25, 3),
        float4(3750, 503, 10.5, 1), float4(4125, 148, 11.0, 0), float4(3562, 503, 11.75, 1),
        float4(3187, 148, 12.25, 2)
    };
    return notes[i];
}

float4 blockAt(uint i)
{
    static const float4 blocks[3] = { float4(-200, 185, 950, 60), float4(1462, 732, 1050, 60), float4(2962, 567, 900, 60) };
    return blocks[i];
}

component Arrow { uint note; }
component Block { uint index; }

prefab Screen { FillsTarget; DrawOrder(0); }
prefab BlockShape { DrawRect; Block; DrawOrder(1); }
prefab NoteShape { DrawRect; Arrow; DrawOrder(2); }

singleton Background : Screen { }
singleton Play {
    float clock;
    float2 position;
    float2 velocity;
    float2 camera;
    uint hits;   // a bit for each note hit
    uint left;   // 1 while she faces left
}

void Start()
{
    for (uint i = 0; i < BlockCount; i++) cmd.Spawn(BlockShape, Block(i));
    for (uint n = 0; n < NoteCount; n++) cmd.Spawn(NoteShape, Arrow(n));
    cmd.Spawn(Character);
}

void Frame()
{
    MovePlayer();
    PlaceBlocks();
    PlaceNotes();
    PlaceCharacter();
    anim.Play();
}

float viewScale() { return CameraZoom * screenSize.y / 1080; }

float4 onScreen(float2 at, float2 size) { return float4((at - Play.camera) * viewScale() + screenSize * 0.5, size * viewScale()); }

/// The note a press hits: the earliest one she touches whose time is near. NoteCount is none.
uint touchedNote()
{
    uint best = NoteCount;
    for (uint i = 0; i < NoteCount; i++) {
        bool open = (Play.hits & (1u << i)) == 0 && abs(noteAt(i).z - Play.clock) <= HitWindow;
        if (open && best == NoteCount && distance(noteAt(i).xy, Play.position) < NoteRadius * 2) best = i;
    }
    return best;
}

void hitNote(uint i)
{
    Play.hits |= 1u << i;
    Play.position = noteAt(i).xy;
    uint direction = uint(noteAt(i).w);
    if (direction == 0) Play.velocity.x = -SideSpeed;
    if (direction == 1) Play.velocity.y = -UpSpeed;
    if (direction == 2) Play.velocity.x = SideSpeed;
    if (direction == 3) Play.velocity.y = DownSpeed;
}

/// Stops her at the blocks: on top of one, under it, or against its side, whichever is nearest.
void stopAtBlocks()
{
    for (uint i = 0; i < BlockCount; i++) {
        float2 half = blockAt(i).zw * 0.5, away = Play.position - blockAt(i).xy - half;
        float2 inside = half + HalfSize - abs(away);
        if (inside.x <= 0 || inside.y <= 0) continue;
        if (inside.y <= inside.x) {
            Play.position.y += away.y < 0 ? -inside.y : inside.y;
            if (Play.velocity.y * away.y < 0) Play.velocity.y = 0;
        } else {
            Play.position.x += away.x < 0 ? -inside.x : inside.x;
            if (Play.velocity.x * away.x < 0) Play.velocity.x = 0;
        }
    }
}

void MovePlayer()
{
    float step = min(dt, 0.03);
    Play.clock += step;
    if (keyPressed(KeyR) || Play.clock > CourseEnd || Play.position.y > FallLimit) {
        Play.clock = 0;
        Play.position = Play.velocity = Play.camera = float2(0, 0);
        Play.hits = Play.left = 0;
    }
    bool pressed = keyPressed(KeyD) || keyPressed(KeySpace);
    uint note = touchedNote();
    if (pressed && note < NoteCount) hitNote(note);

    float fall = min(Play.velocity.y + Gravity * step, MaxFall);
    Play.position += float2(Play.velocity.x, (min(Play.velocity.y, MaxFall) + fall) * 0.5) * step;
    Play.velocity.y = fall;
    stopAtBlocks();
    if (Play.velocity.x != 0) Play.left = Play.velocity.x < 0 ? 1 : 0;
    Play.camera = lerp(Play.camera, Play.position, 1 - exp(-CameraPull * step));
}

void PlaceBlocks(ref DrawRect r, in Block b) { r.rect = onScreen(blockAt(b.index).xy, blockAt(b.index).zw); }

/// A note's square leaves room for the ring that closes on it.
void PlaceNotes(ref DrawRect r, in Arrow a) { r.rect = onScreen(noteAt(a.note).xy - NoteRadius * 3, float2(NoteRadius, NoteRadius) * 6); }

void PlaceCharacter(ref DrawRect r, ref Pose p, ref anim.Player player, Character)
{
    r.rect = onScreen(Play.position - CharacterBox * 0.5, float2(CharacterBox, CharacterBox));
    p.facing = Play.left == 1 ? -1 : 1;
    anim.go(player, Idle);
}

float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

/// Square specks that fade in and out where they are, one to a cell at most.
float specks(float2 world, float cell, float size, float seed)
{
    float2 at = floor(world / cell);
    float life = time + hash(at + seed) * 7, turn = floor(life);
    float2 middle = (at + 0.1 + 0.8 * float2(hash(at + turn + seed), hash(at - turn + seed + 5))) * cell;
    float2 off = abs(world - middle);
    return max(off.x, off.y) < size * 0.5 ? sin(frac(life) * 3.14159) : 0;
}

/// Near black with a faint grid, so her speed can be seen, and the scene's white and red specks.
colour BackgroundLook(Background, Pixel px)
{
    float2 world = (px.uv - 0.5) * screenSize / viewScale() + Play.camera;
    float2 line = abs(frac(world / 200 + 0.5) - 0.5) * 200 * viewScale();
    float3 c = lerp(float3(0.17, 0.17, 0.17), float3(0.24, 0.24, 0.24), saturate(1.5 - min(line.x, line.y)));
    c = lerp(c, float3(0.94, 0, 0.36), specks(world, 120, 9, 3) * 0.8);
    c = lerp(c, float3(1, 1, 1), specks(world, 155, 4, 11));
    return float4(c, 1);
}

colour BlockLook(BlockShape, Pixel px) { return float4(0.42, 0.42, 0.42, 1); }

/// A violet arrow in a circle, a ring that closes on it at its time, and nothing once it is hit.
colour NoteLook(in Arrow a, in DrawRect r, Pixel px)
{
    if ((Play.hits & (1u << a.note)) != 0) return float4(0, 0, 0, 0);
    float sharpness = r.rect.z / (NoteRadius * 6);
    float2 p = (px.uv - 0.5) * NoteRadius * 6;
    uint direction = uint(noteAt(a.note).w);
    float2 q = direction == 0 ? -p : direction == 1 ? float2(-p.y, p.x) : direction == 2 ? p : float2(p.y, -p.x);
    float wait = noteAt(a.note).z - Play.clock, away = length(p);
    float disc = saturate(0.5 - (away - NoteRadius) * sharpness);
    float arrow = saturate(0.5 - (max(abs(q.y) + q.x - 18, -q.x - 8)) * sharpness);
    float ring = wait > 0 && wait < 0.8 ? saturate(0.5 - (abs(away - NoteRadius * (1 + wait * 2.4)) - 1.5) * sharpness) : 0;
    float3 violet = float3(0.93, 0.51, 0.93);
    float3 c = lerp(violet, float3(0.12, 0.05, 0.12), arrow * disc);
    return float4(c, max(disc, ring) * (wait < -HitWindow ? 0.25 : 1));
}
