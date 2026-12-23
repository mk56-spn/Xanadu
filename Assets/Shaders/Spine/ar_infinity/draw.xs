module ar_infinity.draw;
using ar_infinity.map as map;
using ar_infinity.shapes;
using ar_infinity.argon as argon;
using ar_infinity.aero as aero;
using ar_infinity.rafis as rafis;
using ar_infinity.cookiezi as cookiezi;
using ar_infinity.whitecat as whitecat;
using ar_infinity.cyber as cyber;
using ar_infinity.apex as apex;
using ar_infinity.frost as frost;
using ar_infinity.winter as winter;

// Draws an osu! map (ar_infinity/map) at an approach rate of minus infinity: all its objects are on the screen from its first
// frame, each until it is tapped. A world makes the map in its Start; each frame it says in `Wanted` where its song is, then calls
// DrawMap. ar_infinity/reference draws the same thing plainly.
//
// - A circle or slider doesn't change until it is tapped, and is tapped from the top of the pile down. So what lies under the next few
//   is kept as finished pictures, "layers": layer j is every object from 32 * j on, over the background. Every 16th is kept for the
//   whole song. The 15 between two of those are made one stretch ahead, a slice of the screen each frame.
// - Each frame draws only the objects above the nearest layer (31 that wait, and those that are fading) and all approach circles.
//   One long slider can last through hundreds of later objects, so those to draw aren't a range: ListLive lists them once a frame.
// - Approach circles shrink all the time, so every one is worked out at every pixel it covers, every frame. Each 8x8 tile has a list of
//   those that can touch it in the next few seconds. The lists are made again and again, a few tiles a frame.
// - The kept layers and the first lists take up to 144 frames to make, with the pile growing on the screen, before the song starts. A new
//   opacity makes them again; the restart at the end doesn't. Layers and lists take 1.3 GB. The picture is 1920x1080 only.
//
const uint Wide = 1920, High = 1080;
const uint TilesWide = Wide / 8, TilesHigh = High / 8, Tiles = TilesWide * TilesHigh, Pixels = Tiles * 64;
const uint LayerObjects = 32;
const uint LiveObjects = 64;             // the most drawn above a layer: 31 that wait, and those that are fading
const uint Stretch = 16;                 // layers from one that is always kept to the next
const uint KeptLayers = 32;              // map.MostObjects / (LayerObjects * Stretch)
const uint NoLayer = 0xFFFFFFFF;
const uint KeptSlices = 4;               // frames a kept layer is made in, while loading
const uint LayerSlices = 16;             // frames a layer is made in, while playing
const uint StretchWork = (Stretch - 1) * LayerSlices;
const uint MostRings = 1024;             // in a tile's list; the fullest has about 610, and 700 when a set covers ListReach pixels
const uint ListFrames = 256;             // frames a set of lists is made in, fewer when a ring moves too far in that time
const float ListReach = 5;               // the most pixels a ring may shrink while a set is in use
const float ShortestLists = 1;           // but a set lasts this many seconds: with a short approach only the next few rings move
const float TileReach = 4.95;            // from a tile's centre to its corner pixels' centres
public const float Forever = 1e7;        // as good as an endless approach: a circle's ring is on it from the start

pool Buffer layers { type: uint2, rows: 132710400 };      // Pixels * (KeptLayers + 2 * Stretch), 21 bits a channel
pool Buffer picture { type: uint2, rows: 2073600 };
pool Buffer frostA { type: uint2, rows: 2073600 };        // Kawase blur ping-pong buffers for the Frost skin
pool Buffer frostB { type: uint2, rows: 2073600 };
pool Buffer uncovered { type: float, rows: 2073600 };       // how much shows through the approach circles over a pixel
pool Buffer liveObjects { type: uint, rows: LiveObjects };   // this frame's objects above the layer, the top one first
pool Buffer rings { type: map.Ring, rows: map.MostObjects };
pool Buffer ringLists { type: uint, rows: 66355200 };     // Tiles * MostRings * 2: one set is drawn from while the other is made
pool Buffer ringCounts { type: uint, rows: 64800 };

/// What the world asks for. `time` is where the song should be this frame: a little after Song.time, or anywhere with `seek`, which takes
/// 16 frames. `restart` goes back to 0 at once, if everything for it has been made. `speed` is the song's, `preempt` the seconds an
/// approach circle takes, `hideRings` leaves approach circles out, `hideCursor` autoplay's cursor.
/// `skin` is one of ar_infinity/map's. `flash` is how far towards white the objects go this frame, 0 to 1, `dim` how
/// much of the playfield's light is gone, and `letterbox` how black osu!'s bars over the top and bottom are.
public singleton Wanted { float time; float opacity = 1; float bgDim = 0.45; float preempt = 1; float speed = 1; bool seek; bool restart; bool hideRings; bool hideCursor; uint skin = 3; float flash; float dim; float letterbox; bool arInfinity; bool hd; bool hr; bool dt; }
singleton Settings { float opacity; float preempt; float fadeIn = 0.4; float frameTime = 0.004; bool arInfinity; }
/// Where the picture is. While `playing` is false, the pile is being made and `time` stands still.
public singleton Song { float time; uint first; uint next; uint last; uint firstRing; uint layer; uint restarts; bool playing; }
public singleton Cache { uint step; uint stretch; uint built; uint waits; float opacity = -1; }
/// How many of `liveObjects` there are, and how many of them, the first ones, have started.
singleton Live { uint count; uint started; }
/// This frame's share of making a layer: objects from `low` up to `high`, over layer `under`, into `into`.
singleton Job { uint low; uint high; uint under; uint into; uint firstTile; uint tiles; }
public singleton Lists { uint shown; uint into; float shownUntil; float from; float until; uint done; uint frames = 256; uint firstTile; uint tiles; bool restart; uint most; }

prefab Full { FillsTarget; DrawOrder(0); }
singleton Sheet : Full { }

/// Call it when the map is another one: its pile is made from the start.
public void showNewMap() { Cache.opacity = -1; }

/// After this, the map is on the screen as it is at Song.time.
public void DrawMap()
{
    PlanFrame();
    ListLive();
    PlaceBalls();
    PlaceRings();
    MakeLayer();
    ListRings();
    DrawRings();
    DrawObjects();
    FrostBlur1();
    FrostBlur2();
    FrostBlur3();
    FrostGlass();
    PlaceTrail();
    PlaceCursor();
    PlaceLight();
}

// ---- The plan ----

uint firstStartingAfter(float time)
{
    uint low = 0, high = map.Map.many;
    while (low < high) { uint mid = (low + high) / 2; if (map.objects[mid].start > time) high = mid; else low = mid + 1; }
    return low;
}
uint firstEndingAfter(float time)
{
    uint low = 0, high = map.Map.many;
    while (low < high) { uint mid = (low + high) / 2; if (map.ends[mid] > time) high = mid; else low = mid + 1; }
    return low;
}
/// The place in `layers` of layer j.
uint slotOf(uint j)
{
    if (j * LayerObjects >= map.Map.many) return NoLayer;
    return j % Stretch == 0 ? j / Stretch : KeptLayers + j % (2 * Stretch);
}
void planLayer(uint j, uint many, uint slice, uint slices)
{
    if (j * LayerObjects >= map.Map.many) return;
    Job.low = j * LayerObjects;
    Job.high = min(Job.low + many, map.Map.many);
    Job.under = slotOf(j + many / LayerObjects);
    Job.into = slotOf(j);
    Job.firstTile = Tiles * slice / slices;
    Job.tiles = Tiles * (slice + 1) / slices - Job.firstTile;
}
/// The stretches this map has: an even number, as neighbours, the last and the first among them, are kept in the two halves of
/// `layers`' end. The added one is empty and starts with the last object.
uint stretches() { uint s = (map.Map.many + LayerObjects * Stretch - 1) / (LayerObjects * Stretch); return max(s + s % 2, 2); }
/// Frames the map's kept layers are made in, and then the rest of what a start needs.
uint keptSteps() { return stretches() * KeptSlices; }
uint loadSteps() { return keptSteps() + Stretch; }
uint stretchOf(float time)
{
    uint next = firstStartingAfter(time);
    return next == map.Map.many ? stretches() - 1 : (next + LayerObjects - 1) / LayerObjects / Stretch;
}

/// Takes the song to Wanted.time once what it needs is there, and works out what this frame makes ahead.
void PlanFrame()
{
    // What a change makes stale is made again before the song goes on.
    float time = Song.time;
    bool seek = Wanted.seek;
    Wanted.seek = false;
    if (seek) time = Wanted.time;
    if (Wanted.preempt != Settings.preempt) { Settings.preempt = Wanted.preempt; seek = true; }
    Settings.opacity = Wanted.opacity;
    if (Cache.opacity != Settings.opacity || map.Map.skin != Wanted.skin || map.Map.bgDim != Wanted.bgDim) { Cache.opacity = Settings.opacity; map.Map.skin = Wanted.skin; map.Map.bgDim = Wanted.bgDim; Cache.step = 0; }
    else if (seek) Cache.step = min(Cache.step, keptSteps());

    Job = Job {};
    Lists.into = 1 - Lists.shown;
    Lists.tiles = 0;

    // Normal osu! mode: only objects within the map's AR preempt window are visible, so no layer cache or ring lists are needed.
    if (!Wanted.arInfinity) {
        map.Map.skin = Wanted.skin;
        map.Map.bgDim = Wanted.bgDim;
        float ar = map.effectiveAR(Wanted.hr);
        Settings.preempt = map.preemptForAR(ar);
        Settings.fadeIn = map.fadeInForAR(ar);
        Settings.arInfinity = false;
        Wanted.seek = false;
        if (Wanted.restart) { Wanted.restart = false; Wanted.time = 0; Song.restarts++; }
        time = Wanted.time;
        Song.time = time;
        Song.playing = true;
        Song.first = firstEndingAfter(time - map.hitTime());
        Song.next = firstStartingAfter(time);
        Song.last = firstStartingAfter(time + Settings.preempt);
        Song.firstRing = firstStartingAfter(time - map.RingFadeTime);
        Song.layer = NoLayer;
        return;
    }

    if (!Settings.arInfinity) { Settings.arInfinity = true; Cache.step = 0; }

    // A set of lists holds for four times the song time it is made in: it is shown while the next is made, and frames may get slower.
    Settings.frameTime = lerp(Settings.frameTime, clamp(dt, 0.004, 0.02), 0.05);
    float pace = Settings.frameTime * Wanted.speed;
    float ahead = min(4 * ListFrames * pace, max(ListReach * Settings.preempt / (3 * circleRadius()), ShortestLists));
    if (Cache.step < loadSteps()) {
        Song.playing = false;
        Cache.stretch = stretchOf(time);
        if (Cache.step < keptSteps()) {
            uint kept = stretches() - 1 - Cache.step / KeptSlices;
            planLayer(kept * Stretch, LayerObjects * Stretch, Cache.step % KeptSlices, KeptSlices);
            Song.layer = Cache.step < KeptSlices ? NoLayer : slotOf((kept + 1) * Stretch);
        }
        else {
            uint n = Cache.step - keptSteps();
            if (n == 0) { Lists.from = time; Lists.until = time + ahead; Lists.most = 0; }
            if (n < Stretch - 1) planLayer(Cache.stretch * Stretch + Stretch - 1 - n, LayerObjects, 0, 1);
            Lists.firstTile = Tiles * n / Stretch;
            Lists.tiles = Tiles * (n + 1) / Stretch - Lists.firstTile;
        }
        Cache.step++;
        if (Cache.step == loadSteps()) {
            Cache.built = 0;
            Lists.done = 0;
            Lists.restart = false;
            Lists.shown = 1 - Lists.shown;
            Lists.shownUntil = Lists.until;
            Song.playing = true;
        }
        Song.first = Song.next = Song.firstRing = 0;
        if (Song.playing) placeSong(time);
    }
    else {
        float to = Wanted.time;
        bool over = Wanted.restart;
        Wanted.restart = false;
        bool wait = false;
        if (Lists.done == Lists.frames && !Lists.restart) showLists();
        if (over) {
            if (Cache.built == StretchWork && Lists.done == Lists.frames && Lists.restart) { to = 0; Song.restarts++; showLists(); }
            else { to = time; wait = true; }
        }
        else if (to > Lists.shownUntil && to < map.Map.lastStart + map.RingFadeTime) { to = time; wait = true; }
        uint stretch = stretchOf(to);
        if (stretch != Cache.stretch) {
            if (Cache.built == StretchWork) { Cache.stretch = stretch; Cache.built = 0; }
            else { to = time; wait = true; }
        }
        if (wait) Cache.waits++;
        time = to;
        placeSong(time);

        if (Cache.built < StretchWork) {
            uint after = (Cache.stretch + 1) % stretches(), done = Cache.built / LayerSlices;
            planLayer(after * Stretch + Stretch - 1 - done, LayerObjects, Cache.built % LayerSlices, LayerSlices);
            Cache.built++;
        }
        bool ending = time > map.Map.lastStart + map.RingFadeTime;
        if (ending && !Lists.restart) { Lists.done = 0; Lists.restart = true; }
        if (Lists.done < Lists.frames) {
            if (Lists.done == 0) { Lists.from = ending ? 0 : time; Lists.until = Lists.from + ahead; Lists.frames = clamp(uint(ahead / 4 / pace), 16, ListFrames); }
            Lists.firstTile = Tiles * Lists.done / Lists.frames;
            Lists.tiles = Tiles * (Lists.done + 1) / Lists.frames - Lists.firstTile;
            Lists.done++;
        }
    }
    Song.time = time;
}

void showLists()
{
    Lists.into = Lists.shown;
    Lists.shown = 1 - Lists.shown;
    Lists.shownUntil = Lists.until;
    Lists.done = 0;
    Lists.restart = false;
}

void placeSong(float time)
{
    Song.first = firstEndingAfter(time - map.hitTime());
    Song.next = firstStartingAfter(time);
    Song.firstRing = firstStartingAfter(time - map.RingFadeTime);
    Song.layer = slotOf((Song.next + LayerObjects - 1) / LayerObjects);
}

// ---- Tiles ----

float2 tileCentre(uint tile) { return float2(tile % TilesWide, tile / TilesWide) * 8 + 4; }
float2 pixelIn(uint tile, uint thread) { return float2(tile % TilesWide, tile / TilesWide) * 8 + float2(thread % 8, thread / 8) + 0.5; }

/// Which runs of an object's curve can show in a tile: a bit for each near enough to be the nearest to some pixel, one bit
/// for a circle, 0 when the object is elsewhere.
uint runsIn(uint i, map.HitObject o, float2 centre, float time)
{
    float grown = time < o.start ? 1 : map.mostGrown();
    float halo = 10 * circleScale();
    if (map.isSpinner(o)) return distance(centre, o.head) <= SpinnerRadius + TileReach + 0.5 ? 1 : 0;
    if (!map.isSlider(o)) return distance(centre, o.head) <= circleRadius() * grown + halo + TileReach + 0.5 ? 1 : 0;
    float far[32];
    float nearest = 1e12;
    uint pieces = map.piecesOf(o), run = map.runOf(o), runs = (pieces + run - 1) / run;
    // The nearest piece is no farther than the far side of any run's circle, so only runs whose near side is closer are measured.
    float close = circleRadius() + halo + TileReach + 0.5;
    for (uint k = 0; k < runs; k++) {
        float4 circle = map.runCircles[i * 32 + k];
        float away = distance(centre, circle.xy);
        far[k] = away - circle.z;
        close = min(close, away + circle.z);
    }
    for (uint k = 0; k < runs; k++) {
        if (far[k] > close + 2 * TileReach + 0.01) { far[k] = 1e6; continue; }
        float least = 1e12;
        for (uint n = k * run; n < min((k + 1) * run, pieces); n++) least = min(least, distance2ToSegment(centre, map.curves[o.curve + n], map.curves[o.curve + n + 1]));
        far[k] = sqrt(least);
        nearest = min(nearest, far[k]);
    }
    bool seen = nearest <= circleRadius() + halo + TileReach + 0.5;
    if (!seen && time >= o.start) {
        seen = distance(centre, o.head) <= circleRadius() * grown + halo + TileReach + 0.5;
        if (map.ballOn(o, time)) seen = seen || distance(centre, map.balls[i].xy) <= circleRadius() * map.followSize() + TileReach + 1;
    }
    if (!seen) return 0;
    if (nearest > 1e5) return 1;             // its head or ball alone
    uint near_ = 0;
    for (uint k = 0; k < runs; k++) if (far[k] <= nearest + 2 * TileReach + 0.01) near_ |= 1u << k;
    return near_;
}

uint2 pack(float3 c)
{
    uint3 v = uint3(saturate(c) * 2097151.0 + 0.5);
    return uint2(v.x | (v.y << 21), (v.y >> 11) | (v.z << 10));
}
float3 unpack(uint2 v) { return float3(v.x & 0x1FFFFF, (v.x >> 21) | ((v.y & 0x3FF) << 11), v.y >> 10) / 2097151.0; }
float3 layerAt(uint slot, uint tile, uint thread, float2 p)
{
    return slot == NoLayer ? map.background(p) : unpack(layers[slot * Pixels + tile * 64 + thread]);
}

/// Draws up to 512 objects over a layer, into another.
[Groups(Job.tiles, 64)] void MakeLayer(uint group, uint thread)
{
    groupshared uint pieces[512];
    groupshared uint touched[16];
    uint tile = Job.firstTile + group, many = Job.high - Job.low;
    float2 centre = tileCentre(tile), p = pixelIn(tile, thread);
    for (uint b = 0; b < (many + 63) / 64; b++) {
        uint n = b * 64 + thread, found = 0;
        if (n < many) found = runsIn(Job.low + n, map.objects[Job.low + n], centre, -1);
        pieces[n] = found;
        uint bits = WaveActiveBallot(found != 0).x;
        if (WaveIsFirstLane()) touched[b * 2 + thread / 32] = bits;
    }
    GroupMemoryBarrierWithGroupSync();
    float4 sum = 0;
    for (uint w = 0; w < (many + 63) / 64 * 2 && sum.a < 0.99999; w++) {
        uint bits = touched[w];
        while (bits != 0) {
            uint n = w * 32 + firstbitlow(bits);
            bits &= bits - 1;
            sum = over(sum, map.objectAt(Job.low + n, map.objects[Job.low + n], pieces[n], p, -1, Cache.opacity));
        }
    }
    layers[Job.into * Pixels + tile * 64 + thread] = pack(sum.rgb + layerAt(Job.under, tile, thread, p) * (1 - sum.a));
}

// ---- The live objects ----

/// Lists the objects DrawObjects draws: those from Song.first up to the layer's start that aren't over. When there are more than fit,
/// the first of those already hit are left out, as nothing else would draw one that waits.
[Groups(1, 64)] void ListLive(uint group, uint thread)
{
    groupshared uint notOver[512];           // a bit an object, map.MostObjects / 32
    uint from = Song.first, to = Settings.arInfinity ? min((Song.next + LayerObjects - 1) / LayerObjects * LayerObjects, map.Map.many) : Song.last;
    uint many = Song.playing && to > from ? to - from : 0, words = (many + 63) / 64 * 2;
    float over_ = Song.time - map.hitTime();
    for (uint b = 0; b < words / 2; b++) {
        uint n = b * 64 + thread;
        uint bits = WaveActiveBallot(n < many && map.objects[from + n].end > over_).x;
        if (WaveIsFirstLane()) notOver[b * 2 + thread / 32] = bits;
    }
    GroupMemoryBarrierWithGroupSync();
    if (thread != 0) return;
    uint all_ = 0, started = 0, hit = Song.next - from;
    for (uint w = 0; w < words; w++) {
        uint bits = notOver[w];
        all_ += countbits(bits);
        if (w * 32 < hit) started += countbits(hit - w * 32 >= 32 ? bits : bits & ((1u << (hit - w * 32)) - 1));
    }
    uint skip = min(all_ > LiveObjects ? all_ - LiveObjects : 0, started), seen = 0, count = 0;
    for (uint w = 0; w < words && count < LiveObjects; w++) {
        uint bits = notOver[w];
        while (bits != 0 && count < LiveObjects) {
            if (seen++ >= skip) liveObjects[count++] = from + w * 32 + firstbitlow(bits);
            bits &= bits - 1;
        }
    }
    Live.count = count;
    Live.started = started - skip;
}

/// One of the objects that are played or go, or of the next two, by a number from 0 to 1; map.Map.many when there is none.
public uint someLiveObject(float random)
{
    uint i = uint(random * 16384.0) % (Live.started + 2);
    return i < Live.count ? liveObjects[i] : map.Map.many;
}

// ---- Approach circles ----

[Threads(LiveObjects)] void PlaceBalls(uint i) { if (i < Live.count) map.placeBall(liveObjects[i], Song.time); }

[Threads(map.Map.many)] void PlaceRings(uint i)
{
    map.HitObject o = map.objects[i];
    float r = map.ringRadius(o.start, Song.time, Settings.preempt), a = map.isSpinner(o) ? 0 : map.ringAlpha(o.start, Song.time, Settings.opacity);
    map.Ring ring;
    ring.centre = o.head;
    ring.inverse = 0.5 / r;
    ring.halfRadius = 0.5 * r;
    ring.colour = map.ringColour(o.style);
    ring.alpha = a;
    rings[i] = ring;
}

/// Lists, in order, the approach circles that touch a tile at some moment from Lists.from to Lists.until.
[Groups(Lists.tiles, 32)] void ListRings(uint group, uint thread)
{
    uint tile = Lists.firstTile + group, set = Lists.into, count = 0;
    uint first = (set * Tiles + tile) * MostRings;
    float2 centre = tileCentre(tile);
    for (uint b = 0; b < map.Map.many; b += 32) {
        uint i = b + thread;
        bool touches = false;
        if (i < map.Map.many) {
            map.HitObject o = map.objects[i];
            float far = distance(centre, o.head);
            float most = map.ringRadius(o.start, Lists.from, Settings.preempt), least = map.ringRadius(o.start, Lists.until, Settings.preempt);
            touches = !map.isSpinner(o) && o.start + map.RingFadeTime > Lists.from && far <= most * (1 + map.RingWidth * 0.5) + 0.5 + TileReach + 0.3
                && far >= least * (1 - map.RingWidth * 0.55) - 0.55 - TileReach - 0.3;
        }
        uint at = count + WavePrefixCountBits(touches);
        if (touches && at < MostRings) ringLists[first + at] = i;
        count += WaveActiveCountBits(touches);
    }
    if (thread == 0) ringCounts[set * Tiles + tile] = min(count, MostRings);
    Lists.most = max(Lists.most, count);
}

// ---- The picture ----

/// 32 bytes: 36, or 16 with the values packed, drew slower.
/// An approach circle as a tile's pixels see it. Its distance from the ring's middle line, (d² - r²) / 2r, is written about the tile's
/// centre: `middle` there, plus `slope` along the way to a pixel, plus `bend` times that way's squared length.
struct NearRing { float2 slope; float middle; float bend; float3 colour; float reach; }

/// Approach circles, from the top one down. In a program of their own, as with the objects' code beside it their loop ran a tenth longer.
[Groups(Tiles, 64)] void DrawRings(uint tile, uint thread)
{
    groupshared NearRing near[64];
    groupshared uint seenThrough[2];
    float2 centre = tileCentre(tile), p = pixelIn(tile, thread);
    float2 way = p - centre;
    float way2 = dot(way, way);

    float3 sum = 0;
    float clear = 1;
    // 64 at a time: each thread fetches one, then every pixel goes through all of them.
    float opaque = map.RingAlpha * Settings.opacity;
    bool ringsOn = Song.playing && !Wanted.hideRings && !Wanted.hd;
    if (!Settings.arInfinity) {
        // Normal osu! mode: draw only the approaching circles in the current AR window, directly without ring lists.
        if (ringsOn) {
            for (uint i = Song.last; i > Song.firstRing; i--) {
                map.Ring ring = rings[i - 1];
                float2 d = p - ring.centre;
                float fadeIn = saturate((Song.time - (map.objects[i - 1].start - Settings.preempt)) / max(Settings.fadeIn, 1e-4));
                float a = i - 1 < Song.next ? ring.alpha : opaque * fadeIn;
                float share = clear * (a * map.ringCover(dot(d, d), ring.inverse, ring.halfRadius));
                sum += ring.colour * share;
                clear -= share;
                if (clear <= 0.001) break;
            }
        }
        picture[tile * 64 + thread] = pack(sum);
        uncovered[tile * 64 + thread] = clear;
        return;
    }
    uint list = Lists.shown * Tiles + tile, left = ringsOn ? ringCounts[list] : 0;
    while (left > 0) {
        uint many = min(left, 64);
        if (thread < many) {
            uint i = ringLists[list * MostRings + left - 1 - thread];
            map.Ring ring = rings[i];
            float2 d = centre - ring.centre;
            NearRing seen;
            seen.slope = 2 * ring.inverse * d;
            seen.middle = dot(d, d) * ring.inverse - ring.halfRadius;
            seen.bend = ring.inverse;
            seen.colour = ring.colour;
            seen.reach = i < Song.next ? -1e6 : map.ringReach(ring.halfRadius);
            near[thread] = seen;
        }
        GroupMemoryBarrierWithGroupSync();
        for (uint n = 0; n < many; n++) {
            NearRing ring = near[n];
            float share = clear * (opaque * saturate(ring.reach - abs(dot(way, ring.slope) + way2 * ring.bend + ring.middle)));
            sum += ring.colour * share;
            clear -= share;
        }
        bool seen = WaveActiveAnyTrue(clear > 0.001);
        if (WaveIsFirstLane()) seenThrough[thread / 32] = seen ? 1 : 0;
        GroupMemoryBarrierWithGroupSync();
        left = seenThrough[0] + seenThrough[1] == 0 ? 0 : left - many;
        GroupMemoryBarrierWithGroupSync();
    }
    // Those of the objects just hit fade out. They are under all others.
    for (uint i = Song.next; i > Song.firstRing && !Wanted.hideRings; i--) {
        map.Ring ring = rings[i - 1];
        float2 d = p - ring.centre;
        float share = clear * (ring.alpha * map.ringCover(dot(d, d), ring.inverse, ring.halfRadius));
        sum += ring.colour * share;
        clear -= share;
    }
    picture[tile * 64 + thread] = pack(sum);
    uncovered[tile * 64 + thread] = clear;
}

/// What the approach circles leave to see: the objects that wait or fade, over a layer. Most tiles are covered, and done at once.
[Groups(Tiles, 64)] void DrawObjects(uint tile, uint thread)
{
    groupshared uint livePieces[LiveObjects];
    groupshared uint liveTouched[2];
    groupshared uint open[2];
    float clear = uncovered[tile * 64 + thread];
    bool any_ = WaveActiveAnyTrue(clear > 0.001);
    if (WaveIsFirstLane()) open[thread / 32] = any_ ? 1 : 0;
    GroupMemoryBarrierWithGroupSync();
    if (open[0] + open[1] == 0) return;

    float2 centre = tileCentre(tile), p = pixelIn(tile, thread);
    uint found = 0;
    if (thread < Live.count) { uint i = liveObjects[thread]; found = runsIn(i, map.objects[i], centre, Song.time); }
    livePieces[thread] = found;
    uint own = WaveActiveBallot(found != 0).x;
    if (WaveIsFirstLane()) liveTouched[thread / 32] = own;
    GroupMemoryBarrierWithGroupSync();

    float3 sum = unpack(picture[tile * 64 + thread]);
    for (uint w = 0; w < 2; w++) {
        uint bits = liveTouched[w];
        while (bits != 0 && clear > 0.001) {
            uint n = w * 32 + firstbitlow(bits);
            bits &= bits - 1;
            uint i = liveObjects[n];
            map.HitObject o = map.objects[i];
            float alpha = Settings.opacity * map.approachAlpha(o, Song.time, Settings.preempt, Settings.fadeIn, Wanted.hd, Settings.arInfinity);
            if (alpha <= 0.001) continue;
            float4 c = map.objectAt(i, o, livePieces[n], p, Song.time, alpha);
            sum += c.rgb * clear;
            clear *= 1 - c.a;
        }
    }
    picture[tile * 64 + thread] = pack(sum + layerAt(Song.layer, tile, thread, p) * clear);
}

// ---- Autoplay's cursor ----

const uint TrailPoints = 24;
const float TrailTime = 0.12;            // seconds of the song its trail goes back
const float CursorRadius = 24;
pool Buffer trail { type: float2, rows: 24 };    // where the cursor is, then where it was
singleton CursorBox { float2 low; float2 high; float size = 1; }

/// A thread a point: on a long slider each one goes through the whole curve.
[Threads(TrailPoints)] void PlaceTrail(uint k)
{
    float time = Song.time - k * TrailTime / (TrailPoints - 1);
    trail[k] = map.cursorAt(firstStartingAfter(time), time);
}

void PlaceCursor()
{
    float2 low = 1e6, high = -1e6;
    for (uint k = 0; k < TrailPoints; k++) { low = min(low, trail[k]); high = max(high, trail[k]); }
    CursorBox.low = low - 64;
    CursorBox.high = high + 64;
    // It is bigger while it holds something, and for a moment after a tap.
    float since = Song.next > 0 ? Song.time - map.objects[Song.next - 1].end : 1;
    CursorBox.size = 1 + 0.3 * saturate(1 - since / 0.1);
}

/// The cursor over a colour: a white disc in a gold ring, and a trail that narrows and fades.
float3 cursorOver(float3 below, float2 p)
{
    if (Wanted.hideCursor || !Song.playing || any(p < CursorBox.low) || any(p > CursorBox.high)) return below;
    float cover = 0;
    for (uint k = 0; k + 1 < TrailPoints; k++) {
        float left = 1 - float(k) / (TrailPoints - 1);
        cover = max(cover, 0.9 * left * saturate(CursorRadius * 0.75 * left + 0.5 - sqrt(distance2ToSegment(p, trail[k], trail[k + 1]))));
    }
    float2 d = (p - trail[0]) / CursorBox.size;
    if (map.Map.skin == map.Argon) return argon.cursorOver(below, d, CursorRadius, cover);
    if (map.Map.skin == map.Aero) return aero.cursorOver(below, d, CursorRadius, cover);
    if (map.Map.skin == map.Rafis) return rafis.cursorOver(below, d, CursorRadius, cover);
    if (map.Map.skin == map.Cookiezi) return cookiezi.cursorOver(below, d, CursorRadius, cover);
    if (map.Map.skin == map.WhiteCat) return whitecat.cursorOver(below, d, CursorRadius, cover);
    if (map.Map.skin == map.Cyber) return cyber.cursorOver(below, d, CursorRadius, cover);
    if (map.Map.skin == map.Apex) return apex.cursorOver(below, d, CursorRadius, cover);
    if (map.Map.skin == map.Frost) return frost.cursorOver(below, d, CursorRadius, cover);
    if (map.Map.skin == map.Winter) return winter.cursorOver(below, d, CursorRadius, cover);
    float3 c = lerp(below, float3(1, 0.93, 0.6), cover);
    float r = length(d);
    c = lerp(c, float3(0, 0, 0), 0.6 * saturate(1 - (r - CursorRadius - 3) / 9));      // a shadow, so it shows on any colour
    c = lerp(c, float3(1, 0.72, 0.1), saturate(CursorRadius + 4.5 - r));
    return lerp(c, float3(1, 1, 1), saturate(CursorRadius - 0.5 - r));
}

// ---- Kawase frosted-glass blur (Frost skin only) ----

uint tilePixelIndex(int2 q)
{
    int2 c = clamp(q, int2(0, 0), int2(int(Wide) - 1, int(High) - 1));
    return uint(c.y / 8) * TilesWide * 64 + uint(c.x / 8) * 64 + uint(c.y % 8) * 8 + uint(c.x % 8);
}

[Groups(Tiles, 64)] void FrostBlur1(uint tile, uint thread)
{
    if (map.Map.skin != map.Frost || !Song.playing) return;
    int2 p = int2(tile % TilesWide * 8 + thread % 8, tile / TilesWide * 8 + thread / 8);
    float3 sum = 0.25 * (
        unpack(picture[tilePixelIndex(p + int2(-2, -2))]) +
        unpack(picture[tilePixelIndex(p + int2( 2, -2))]) +
        unpack(picture[tilePixelIndex(p + int2(-2,  2))]) +
        unpack(picture[tilePixelIndex(p + int2( 2,  2))])
    );
    frostA[tile * 64 + thread] = pack(sum);
}

[Groups(Tiles, 64)] void FrostBlur2(uint tile, uint thread)
{
    if (map.Map.skin != map.Frost || !Song.playing) return;
    int2 p = int2(tile % TilesWide * 8 + thread % 8, tile / TilesWide * 8 + thread / 8);
    float3 sum = 0.25 * (
        unpack(frostA[tilePixelIndex(p + int2(-4, -4))]) +
        unpack(frostA[tilePixelIndex(p + int2( 4, -4))]) +
        unpack(frostA[tilePixelIndex(p + int2(-4,  4))]) +
        unpack(frostA[tilePixelIndex(p + int2( 4,  4))])
    );
    frostB[tile * 64 + thread] = pack(sum);
}

[Groups(Tiles, 64)] void FrostBlur3(uint tile, uint thread)
{
    if (map.Map.skin != map.Frost || !Song.playing) return;
    int2 p = int2(tile % TilesWide * 8 + thread % 8, tile / TilesWide * 8 + thread / 8);
    float3 sum = 0.25 * (
        unpack(frostB[tilePixelIndex(p + int2(-7, -7))]) +
        unpack(frostB[tilePixelIndex(p + int2( 7, -7))]) +
        unpack(frostB[tilePixelIndex(p + int2(-7,  7))]) +
        unpack(frostB[tilePixelIndex(p + int2( 7,  7))])
    );
    frostA[tile * 64 + thread] = pack(sum);
}

/// Composites the Kawase-blurred buffer inside the top waiting circles so circles underneath appear frosted through real glass.
[Groups(Tiles, 64)] void FrostGlass(uint tile, uint thread)
{
    if (map.Map.skin != map.Frost || !Song.playing) return;
    float2 p = pixelIn(tile, thread);
    uint idx = tile * 64 + thread;
    float mask = 0;
    uint last = min(Song.next + 4, Song.last);
    for (uint i = Song.next; i < last; i++) {
        map.HitObject o = map.objects[i];
        if (map.isSpinner(o)) continue;
        float a = Settings.opacity * map.approachAlpha(o, Song.time, Settings.preempt, Settings.fadeIn, Wanted.hd, Settings.arInfinity);
        if (a <= 0.05) continue;
        mask = max(mask, frost.glassMask(p - o.head) * a);
    }
    if (mask <= 0.001) return;
    float3 sharp = unpack(picture[idx]);
    float3 blurred = unpack(frostA[idx]);
    picture[idx] = pack(lerp(sharp, blurred, saturate(mask * 0.85)));
}

// ---- Flashlight ----

/// Darkness everywhere but around autoplay's cursor, as with osu!'s Flashlight: `radius` in pixels, the share of it that is soft edge,
/// how dark it is outside, and the seconds the light takes to catch up with the cursor.
public singleton Light { bool on; float radius = 280; float softness = 0.35; float darkness = 1; float delay = 0.12; bool dimOnSliders = true; float2 at; float dim; }
const float HeldLight = 0.2, DimTime = 0.05;     // what is left of the light while a slider is held, and how soon

void PlaceLight()
{
    Light.at = lerp(trail[0], Light.at, exp(-dt / max(Light.delay, 1e-4)));
    bool held = false;
    if (Song.next > 0) { map.HitObject o = map.objects[Song.next - 1]; held = map.isSlider(o) && Song.time < o.end; }
    Light.dim = lerp(held && Light.dimOnSliders ? 1 - HeldLight : 0, Light.dim, exp(-dt / DimTime));
}

/// A colour as the flashlight leaves it.
public float3 lit(float3 c, float2 p)
{
    if (!Light.on) return c;
    float edge = smoothstep(Light.radius * (1 - Light.softness) - 1, Light.radius, distance(p, Light.at));
    return c * (1 - max(edge * Light.darkness, Light.dim));
}

/// A brighter colour goes further, so the background stays dark.
float3 flashed(float3 c) { return lerp(c, float3(1, 1, 1), Wanted.flash * max(c.r, max(c.g, c.b))); }

const float LetterboxHeight = 112;
float3 dimmed(float3 c, float2 p) { return c * ((1 - Wanted.dim) * (1 - Wanted.letterbox * saturate(1 - min(p.y, High - p.y) / LetterboxHeight))); }

[Opaque]
colour SheetLook(Sheet, Pixel px)
{
    uint2 at = min(uint2(px.screenUv * float2(Wide, High)), uint2(Wide - 1, High - 1));
    uint tile = at.y / 8 * TilesWide + at.x / 8;
    float2 p = at + 0.5;
    float3 field = flashed(unpack(picture[tile * 64 + at.y % 8 * 8 + at.x % 8]));
    return float4(cursorOver(dimmed(lit(field, p), p), p), 1);
}
