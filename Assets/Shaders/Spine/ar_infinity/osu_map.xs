module ar_infinity.osu_map;
using ar_infinity.map as map;
using ar_infinity.shapes;
using ar_infinity.draw as draw;
using ar_infinity.kiai as kiai;
using ar_infinity.breaks as breaks;
using ar_infinity.combo as combo;
using engine.osu as osu;
using engine.sound;

// Takes in the map engine.osu opened, in place of the one before: from the playfield's units to pixels at 1080p, and into the shape
// ar_infinity/map draws from. Call Take in the frame where a map arrived and
// was found, before draw.DrawMap.

const float PixelsPerUnit = 2.25;        // a playfield of 512x384 units
const float2 Corner = float2(384, 108);
float2 pixels(float2 p, bool flipY) { return round((Corner + float2(p.x, flipY ? 384 - p.y : p.y) * PixelsPerUnit) * 16) / 16; }

/// `hits` is how many rows of osu.osuHits the map has. `refused` is how many objects it has when there is no room for it.
public singleton Taken { Song song; uint hits; uint refused; uint curves; bool hr; bool ready; }

public void Take()
{
    TakeInfo();
    Taken.hr = draw.Wanted.hr;
    TakeObjects();
    TakeCurves();
    TakeKiai();
    TakeBreaks();
    TakeCombo();
    map.Measure();
}

/// Re-applies Hard Rock (CS * 1.3 and vertical flip) from the unmodified source pools when `hr` changes.
public void SetHardRock(bool hr)
{
    if (!Taken.ready || Taken.hr == hr) return;
    Taken.hr = hr;
    Circles.radius = map.radiusForCS(map.effectiveCS(hr));
    TakeObjects();
    TakeCurves();
    map.Measure();
    draw.showNewMap();
}

void TakeInfo()
{
    osu.MapInfo info = osu.osuInfo[0];
    bool fits = info.objects <= map.MostObjects && info.curves <= map.MostCurvePoints && info.hits <= osu.osuHits.rows && info.combo <= combo.MostTimes;
    Taken.refused = fits ? 0 : info.objects;
    map.Map.many = fits ? info.objects : 0;
    Taken.curves = fits ? info.curves : 0;
    Taken.hits = fits ? info.hits : 0;
    Taken.ready = fits;
    combo.Combo.many = fits ? info.combo : 0;
    Taken.song.keyLo = osu.Maps.request.keyLo;
    Taken.song.keyHi = osu.Maps.request.keyHi;
    map.Map.circleSize = info.circleSize;
    map.Map.approachRate = info.approachRate;
    Circles.radius = map.radiusForCS(map.effectiveCS(draw.Wanted.hr));
    map.Map.border = osu.osuColours[0].rgb;
    for (uint i = 0; i < info.colours; i++) map.Map.colours[i] = osu.osuColours[1 + i];
    map.Map.lastStart = map.Map.many > 0 ? osu.osuObjects[map.Map.many - 1].start : 0;
    float last = 0;
    for (uint i = 0; i < map.Map.many; i++) last = max(last, osu.osuObjects[i].end);
    map.Map.lastEnd = last;
    draw.showNewMap();
}

[Threads(map.Map.many)] void TakeObjects(uint i)
{
    osu.MapObject from = osu.osuObjects[i];
    map.HitObject o;
    o.head = pixels(from.head, Taken.hr);
    o.start = from.start;
    o.end = from.end;
    o.style = map.styleOf(from.combo % max(osu.osuInfo[0].colours, 1), from.pieces, from.number, from.slides)
        | (from.kind == osu.Slider ? map.SliderBit : from.kind == osu.Spinner ? map.SpinnerBit : 0);
    o.curve = from.curve;
    map.objects[i] = o;
}
[Threads(Taken.curves)] void TakeCurves(uint i)
{
    float2 q = osu.osuCurves[i];
    map.curves[i] = Corner + float2(q.x, Taken.hr ? 384 - q.y : q.y) * PixelsPerUnit;
}
[Threads(kiai.MostSections)] void TakeKiai(uint i)
{
    kiai.Section s = {};
    if (i < osu.osuInfo[0].kiai) { osu.MapKiai k = osu.osuKiai[i]; s.start = k.start; s.end = k.end; s.firstBeat = k.firstBeat; s.beat = k.beat; }
    kiai.sections[i] = s;
}
[Threads(breaks.MostBreaks)] void TakeBreaks(uint i)
{
    breaks.Break b = {};
    if (i < osu.osuInfo[0].breaks) { osu.MapBreak from = osu.osuBreaks[i]; b.start = from.start; b.end = from.end; b.letterbox = osu.osuInfo[0].letterbox; }
    breaks.breaks[i] = b;
}
[Threads(combo.Combo.many)] void TakeCombo(uint i) { combo.times[i] = osu.osuCombo[i]; }
