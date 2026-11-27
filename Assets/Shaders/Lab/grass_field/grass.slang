// Amplification: a field of grass that is never stored. The ground is 16 x 16 patches, a copy each;
// the draw's task stage weighs them and launches up to four mesh workgroups for a patch, more the
// nearer it is to the camera, none when it is off screen. Each workgroup grows 16 blades where a hash
// of its patch, its `launch` and the blade puts them, bent by the wind as it places their corners:
// no list, no pass, nothing kept from frame to frame.
import xanadu;

static const uint ACROSS = 16;                   // patches each way
static const uint PATCHES = ACROSS * ACROSS;
static const float PATCH = 60;                   // a patch's side
static const uint BLADES = 16;                   // blades a mesh workgroup grows
static const uint CORNERS = 7;                   // a blade's: three pairs up its sides and a tip
static const uint FACES = 5;                     // a blade's triangles
static const float2 VIEW = float2(960, 540);     // half the view the camera sees: the 1920 x 1080 stage

/// Turns a second round the field.
[Default(0.03)] uniform float spin;
/// How hard the wind bends the blades.
[Default(1)] uniform float wind;
/// Mesh workgroups a patch at the camera's centre launches (fewer further off).
[Default(4)] uniform int most;

Camera camera() { return Camera(900).orbited(time * spin, 0.45); }

/// Patch p's middle on the ground (y down is up the screen, so the ground is y = 0 and blades grow to -y).
float3 middleOf(uint p)
{
    uint row = p / ACROSS, column = p % ACROSS;
    float2 cell = (float2(column, row) - ACROSS * 0.5 + 0.5) * PATCH;
    return float3(cell.x, 0, cell.y);
}

/// How many workgroups patch `copy` launches: by how big it shows, none off screen.
uint grow()
{
    float3 middle = middleOf(copy);
    Camera c = camera();
    float reach = PATCH * 0.75;
    float2 at = c.projected(middle);
    if (c.depth(middle) + reach <= 1.0 || any(abs(at) - c.across(middle, reach) * 0.5 > VIEW))
        return 0;
    float share = saturate(c.across(middle, reach) / 160.0);
    return clamp(uint(ceil(share * float(most))), 1u, 32u);
}

[MeshDraw(112, 80, shade: paint, task: grow, copies: PATCHES)]
MeshPart blades(MeshPart m)
{
    uint k = m.thread, b = k / CORNERS, c = k % CORNERS;
    uint3 seed = uint3(copy, launch, b);
    float3 root = middleOf(copy) + float3(random(seed) - 0.5, 0, random(seed + 7u) - 0.5) * PATCH;
    float height = 30 + 40 * random(seed + 13u);
    float facing = random(seed + 29u) * TAU;
    float up = float(c / 2) / 3.0;                                // 0, 1/3, 2/3 up the sides, 1 at the tip
    float side = c == 6 ? 0.0 : (c % 2 == 0 ? -1.0 : 1.0) * 3.0 * (1.0 - up);
    // Bent by the wind more the higher up: a gust rolling across the field.
    float gust = sin(time * 1.7 + root.x * 0.01 + root.z * 0.013) * 0.5 + 0.5;
    float lean = wind * (0.3 + 0.7 * gust) * up * up;
    float3 across = float3(cos(facing), 0, sin(facing));
    // Up is -y; leaning carries the top downwind and lowers it a little.
    float3 p = root + across * side + float3(0.5, 0.3, 0.2) * lean * height - float3(0, height * up, 0);
    m.corner.place(p, camera());
    m.corner.world = p;
    m.corner.normal = normalize(float3(-across.z, -0.3, across.x));
    m.corner.uv = float2(c % 2, up);
    m.corner.colour = float4(lerp(float3(0.10, 0.30, 0.08), float3(0.55, 0.80, 0.30), up) * (0.8 + 0.4 * random(seed + 41u)), 1);
    uint t = k / FACES, j = k % FACES, base = t * CORNERS;
    m.triangle = base + (j % 2 == 0 ? uint3(j, j + 1, j + 2) : uint3(j, j + 2, j + 1));
    return m;
}

float4 paint(ItemInput i) { return mesh.lit(i, camera(), i.colour); }

void graph() { blades(frame); }
