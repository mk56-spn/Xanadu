module ar_infinity.kiai;
using ar_infinity.draw as draw;

// osu!'s kiai time, the parts of a song its mapper marked, mostly the choruses: everything on the screen flashes with the beat, and as one
// starts, two fountains of stars go up from the bottom. A world fills `sections`, calls MakeStars once and Update after draw.DrawMap.
//
// All of it follows from the song's time alone, so it is right after a skip and stands still in a pause.

/// One part: from `start` to `end`, with its beats `beat` seconds apart, one of them at `firstBeat`. In order of time; unused rows are 0.
public struct Section { float start; float end; float firstBeat; float beat; }
public const uint MostSections = 1024;
public pool Buffer sections { type: Section, rows: 1024 };

/// `strength` is how white a beat makes the brightest colours, 0 to 1.
public singleton Kiai { bool on = true; float strength = 0.35; bool stars = true; }

const float ShortestFlash = 0.34;        // seconds: faster beats flash every other time, as more than three flashes a second can harm

const uint StarsEach = 48, Fountains = 2, Bursts = 2;       // a start's stars can still be falling at the next start
const float BurstTime = 0.8, StarLife = 1.5;                // seconds a fountain runs, and a star lasts
const float Gravity = 1500;                                 // pixels a second, each second

/// Screen pixels to one of the picture's, which is 1920 wide; the preview can be smaller.
float pictureScale() { return screenSize.x / 1920; }

/// Which star of a fountain, on which side, of the last start or the one before.
component StarSlot { uint index; uint side; uint burst; }
component Flight { float turn; float alpha; float size; }
prefab Star { StarSlot; Flight; DrawRect; DrawOrder(1); }

public void MakeStars()
{
    for (uint i = 0; i < StarsEach * Fountains * Bursts; i++)
        cmd.Spawn(Star, StarSlot(i % StarsEach, i / StarsEach % Fountains, i / (StarsEach * Fountains)));
}

/// How many sections have started: the last of them is the one before this.
singleton Now { uint started; }

public void Update()
{
    FindSection();
    MoveStars();
}

void FindSection()
{
    float time = draw.Song.time;
    uint started = 0;
    while (started < MostSections && sections[started].end > 0 && sections[started].start <= time) started++;
    Now.started = started;
    draw.Wanted.flash = 0;
    if (!Kiai.on || started == 0 || !draw.Song.playing) return;
    Section s = sections[started - 1];
    if (time >= s.end) return;
    bool tooFast = s.beat < ShortestFlash * draw.Wanted.speed;
    float left = 1 - frac((time - s.firstBeat) / (tooFast ? 2 * s.beat : s.beat));
    draw.Wanted.flash = Kiai.strength * left * left;
}

float hash(float n) { return frac(sin(n * 127.1) * 43758.5453); }

void MoveStars(in StarSlot s, ref Flight f, ref DrawRect r)
{
    r.rect = 0;
    if (!Kiai.on || !Kiai.stars || !draw.Song.playing || Now.started <= s.burst) return;
    uint n = Now.started - 1 - s.burst;
    float share = float(s.index) / StarsEach, age = draw.Song.time - sections[n].start - share * BurstTime;
    if (age < 0 || age > StarLife) return;

    // The fountain swings from the screen's side to its middle as it runs.
    float seed = n * 7.31 + s.index * 1.37 + s.side * 0.53;
    float inward = s.side == 0 ? 1 : -1, across = inward * (lerp(-160, 420, share) + 180 * (hash(seed) - 0.5));
    float up = lerp(1250, 1700, hash(seed + 0.17));
    float2 at = float2(s.side == 0 ? 330 : 1590, 1100) + float2(across * age, (0.5 * Gravity * age - up) * age);

    f.size = lerp(16, 34, hash(seed + 0.31));
    f.turn = 6.2831853 * hash(seed + 0.47) + inward * lerp(2, 6, hash(seed + 0.61)) * age;
    f.alpha = saturate((StarLife - age) / 0.5);
    float around = f.size * 1.4 + 2;
    r.rect = float4(at - around, around * 2, around * 2) * pictureScale();
}

/// Signed distance to a five-pointed star with its points `r` from the middle: negative inside.
float starDistance(float2 p, float r)
{
    const float2 k1 = float2(0.809016994, -0.587785252), k2 = float2(-0.809016994, -0.587785252);
    p.x = abs(p.x);
    p -= 2 * max(dot(k1, p), 0) * k1;
    p -= 2 * max(dot(k2, p), 0) * k2;
    p.x = abs(p.x);
    p.y -= r;
    float2 side = 0.5 * float2(-k1.y, k1.x) - float2(0, 1);
    float along = clamp(dot(p, side) / dot(side, side), 0, r);
    return length(p - side * along) * sign(p.y * side.x - p.x * side.y);
}

/// White in gold, over a shadow that sets it off from the pile. The flashlight's darkness takes it too.
[Blend(Premultiplied)]
colour StarLook(in Flight f, Star, Pixel px)
{
    float s = sin(f.turn), c = cos(f.turn), scale = pictureScale();
    float2 p = float2(c * px.local.x + s * px.local.y, c * px.local.y - s * px.local.x) / scale;
    float far = starDistance(p, f.size);
    float shadow = 0.55 * saturate(1 - far / (0.35 * f.size)), star = saturate(0.5 - far * scale), heart = saturate(0.5 - (far + 0.13 * f.size) * scale);
    float3 paint = lerp(float3(1, 0.70, 0.12), float3(1, 0.98, 0.88), heart);
    return float4(draw.lit(paint, px.screenUv * float2(1920, 1080)) * star, max(shadow, star)) * f.alpha;
}
