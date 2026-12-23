module ar_infinity.reference;
using ar_infinity.map as map;
using ar_infinity.shapes;

// The map of ar_infinity/ar_infinity drawn plainly: every circle, slider and approach circle is an entity with a rect of its own, blended
// in order into a float target. This is what the fast one is timed against and what its picture has to match.

[Default(1)] uniform float skinOpacity;
[Default(1)] uniform float songSpeed;
[Default(0)] uniform float preempt;      // seconds; 0 is the map's length
[Default(-1)] uniform float holdAt;      // a moment of the song to stay at

pool Surface pile[1] { format: rgba32f, size: screen, life: one_frame };

singleton Song { float time; }
outbox uint report[8];

component Subject { uint index; }
tag Ring;
Target pileTarget() { Target t = {}; t.target = pile.claim(); return t; }
prefab Body { Subject; DrawRect; DrawOrder; pileTarget(); }
prefab ApproachCircle { Ring; Subject; DrawRect; DrawOrder; pileTarget(); }
prefab Full { FillsTarget; DrawOrder(0); }
singleton Sheet : Full { }

void Start()
{
    map.MakeMap();
    MakeBodies();
    MakeRings();
}

void MakeBodies() { for (uint i = 0; i < map.Objects; i++) { cmd.Spawn(Body, Subject(i), DrawOrder(map.Objects - i)); } }
void MakeRings() { for (uint i = 0; i < map.Objects; i++) { cmd.Spawn(ApproachCircle, Subject(i), DrawOrder(map.Objects + 1 + i)); } }

void Frame()
{
    UpdateSong();
    PlaceBalls();
    PlaceBodies();
    PlaceRings();
}

void UpdateSong()
{
    Song.time = holdAt >= 0 ? holdAt : Song.time + dt * songSpeed;
    if (Song.time > map.Map.lastEnd + 1.5) Song.time = 0;
    report[0] = asuint(Song.time);
    report[1] = 1;
    report[2] = map.Map.sliders;
    report[3] = asuint(map.Map.lastEnd);
}

[Threads(map.Map.many)] void PlaceBalls(uint i) { map.placeBall(i, Song.time); }

float preemptTime() { return preempt > 0 ? preempt : map.Map.lastStart; }

void PlaceBodies(in Subject s, ref DrawRect r, !Ring)
{
    map.HitObject o = map.objects[s.index];
    if (s.index >= map.Map.many || Song.time >= o.end + map.hitTime()) { r.rect = 0; return; }
    float2 low = o.head, high = o.head;
    if (map.isSlider(o)) {
        for (uint k = 0; k <= map.piecesOf(o); k++) {
            float2 p = map.curves[o.curve + k];
            low = min(low, p);
            high = max(high, p);
        }
    }
    float around = map.isSpinner(o) ? SpinnerRadius + 2 : circleRadius() * (Song.time < o.start ? 1 : map.isSlider(o) ? map.followSize() : map.mostGrown()) + 2;
    r.rect = float4(low - around, high - low + around * 2);
}

void PlaceRings(in Subject s, ref DrawRect r, Ring)
{
    map.HitObject o = map.objects[s.index];
    float around = map.ringRadius(o.start, Song.time, preemptTime()) * 1.05 + 2;
    r.rect = s.index >= map.Map.many || map.isSpinner(o) || Song.time >= o.start + map.RingFadeTime ? 0 : float4(o.head - around, around * 2, around * 2);
}

[Blend(Premultiplied)]
colour BodyLook(in Subject s, Body, Pixel px)
{
    return map.objectAt(s.index, map.objects[s.index], 0xFFFFFFFF, px.screenUv * screenSize, Song.time, skinOpacity);
}

[Blend(Premultiplied)]
colour RingLook(in Subject s, ApproachCircle, Pixel px)
{
    map.HitObject o = map.objects[s.index];
    float2 d = px.screenUv * screenSize - o.head;
    float r = map.ringRadius(o.start, Song.time, preemptTime());
    float a = map.ringAlpha(o.start, Song.time, skinOpacity) * map.ringCover(dot(d, d), 0.5 / r, 0.5 * r);
    return float4(map.comboColour(o.style) * a, a);
}

[Opaque]
colour SheetLook(Sheet, Pixel px)
{
    float4 pileHere = sampleSurface(pile.claim(), px.screenUv);
    return float4(pileHere.rgb + map.background(px.screenUv * screenSize) * (1 - pileHere.a), 1);
}
