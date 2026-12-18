module engine.view;

// A view of the 3D world: an entity wearing View is an eye draws see through. Space is xanadu.space's: x right, y
// down, z ahead. The eye is the View with no Target; a View with a Target draws that surface (a shadow cascade, a face
// of a cubemap): a pass draws through the view of the surface it draws, or the eye when none has it (viewDrawing). A
// scene moves its views by writing View (viewLooking, viewOrtho, viewFace make them); draws and detail read them from
// view_find at the time they run, so views need no order against the scene's systems.

public const float ViewNear = 0.05;
public const float ViewFar = 2000.0;

/// World to clip as four rows (clip y up, depth 0 near to 1 far), the eye's place, and how many pixels a unit covers
/// one unit away (eye.w): what detail is worked out from.
public component View {
    float4 row0;
    float4 row1;
    float4 row2;
    float4 row3;
    float4 eye;
}

/// The eye at `at`, turned `yaw` round the upright axis (0 looks along +z) and tipped `pitch` down, seeing `fov`
/// radians from top to bottom of a 16:9 stage (1080 pixels high).
public View viewLooking(float3 at, float yaw, float pitch, float fov)
{
    float3 ahead = float3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch));
    float3 right = float3(cos(yaw), 0.0, -sin(yaw));
    float3 down = cross(ahead, right);
    float focal = 1.0 / tan(fov * 0.5);
    float sx = focal * (1080.0 / 1920.0), sy = focal;
    float a = ViewFar / (ViewFar - ViewNear), b = -ViewNear * a;
    View v;
    v.row0 = float4(right * sx, -dot(right, at) * sx);
    v.row1 = float4(-down * sy, dot(down, at) * sy);
    v.row2 = float4(ahead * a, -dot(ahead, at) * a + b);
    v.row3 = float4(ahead, -dot(ahead, at));
    v.eye = float4(at, focal * 540.0);
    return v;
}

/// Looking along unit `ahead` at `middle` with no perspective: `across` metres from the middle to each side, and
/// `deep` metres either way along `ahead` mapped onto depth 0..1; `pixels` across the surface it draws.
public View viewOrtho(float3 middle, float3 ahead, float across, float deep, float pixels)
{
    float3 side = abs(ahead.y) < 0.99 ? float3(0.0, -1.0, 0.0) : float3(0.0, 0.0, 1.0);
    float3 right = normalize(cross(side, ahead));
    float3 down = cross(ahead, right);
    float k = 1.0 / across;
    View v;
    v.row0 = float4(right * k, -dot(right, middle) * k);
    v.row1 = float4(-down * k, dot(down, middle) * k);
    v.row2 = float4(ahead * (0.5 / deep), 0.5 - dot(ahead, middle) * (0.5 / deep));
    v.row3 = float4(0.0, 0.0, 0.0, 1.0);
    v.eye = float4(middle, pixels * 0.5 * k);
    return v;
}

/// Face `face` of a cube round `at` (+x, -x, +y, -y, +z, -z, the usual cubemap order), seen square through 90 degrees
/// onto `pixels` across.
public View viewFace(float3 at, uint face, float pixels)
{
    static const float3 aheads[6] = { float3(1.0, 0.0, 0.0), float3(-1.0, 0.0, 0.0), float3(0.0, 1.0, 0.0),
        float3(0.0, -1.0, 0.0), float3(0.0, 0.0, 1.0), float3(0.0, 0.0, -1.0) };
    static const float3 downs[6] = { float3(0.0, 1.0, 0.0), float3(0.0, 1.0, 0.0), float3(0.0, 0.0, -1.0),
        float3(0.0, 0.0, 1.0), float3(0.0, 1.0, 0.0), float3(0.0, 1.0, 0.0) };
    float3 ahead = aheads[face], down = downs[face];
    float3 right = cross(down, ahead);
    float a = ViewFar / (ViewFar - ViewNear), b = -ViewNear * a;
    View v;
    v.row0 = float4(right, -dot(right, at));
    v.row1 = float4(-down, dot(down, at));
    v.row2 = float4(ahead * a, -dot(ahead, at) * a + b);
    v.row3 = float4(ahead, -dot(ahead, at));
    v.eye = float4(at, pixels * 0.5);
    return v;
}

/// The view a pass draws through: the one whose Target is the pass's surface, else the eye (id + 1; 0: none).
public uint viewDrawing(uint* eye, uint* drawing)
{
    uint v = drawing[passSurface & 255u];
    return v != 0u ? v : eye[0];
}

/// A world point in clip space.
public float4 viewClip(View v, float3 p)
{
    float4 h = float4(p, 1.0);
    return float4(dot(v.row0, h), dot(v.row1, h), dot(v.row2, h), dot(v.row3, h));
}

/// How many pixels across something `size` wide at `p` looks (0 behind the eye).
float viewPixels(View v, float3 p, float size)
{
    float ahead = dot(v.row3, float4(p, 1.0));
    return ahead > ViewNear ? size * v.eye.w / ahead : size * v.eye.w / ViewNear;
}

/// The views, every frame: found[0] is the eye's id + 1 (0: none yet), drawing[s] the id + 1 of the view that draws
/// surface s.
public system view_find
    each entity e (in View v)
{
    list uint found[1];
    list uint drawing[256];
    if (has<Target>(e.id)) drawing[get<Target>(e.id).target.id & 255u] = e.id + 1u;
    else found[0] = e.id + 1u;
}
