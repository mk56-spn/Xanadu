module mockups.tracks;
using ui.ui2d as ui;
using ui.theme;
using engine.text;
using mockups.kit as kit;

// The timeline's rows and the frame time chart, drawn from one made-up recording: six seconds, with the playhead at Now.

public const uint Input = 0, Music = 1, Beats = 2, Streams = 3, Spawned = 4, FrameTime = 5, Ruler = 6;
public const float Seconds = 6, Now = 4.58;
const float BeatLength = 0.4;

/// One row of the recording. `inset` is the space above and below its marks. `flags` adds the second lines, the playhead, or its knob.
public component Track { uint kind; float inset = 4; float radius = 2; uint flags = 3; }
public const uint Grid = 1, Playhead = 2, Knob = 4;
prefab TrackRow : ui.Widget { ui.CustomDraw; Track; }

public Entity addTrack(Entity parent, uint kind, float height, float inset = 4, float radius = 2, uint flags = 3)
{
    return cmd.SpawnChild(parent, TrackRow, Track(kind, inset, radius, flags), ui.Box(float2(0, height)));
}

float hash(float n) { return frac(sin(n * 127.1 + 3.7) * 43758.5453); }

/// Start and length of the streams, in seconds, and the arm each is held by.
float3 streamAt(uint i)
{
    static const float3 streams[7] = {
        float3(0.4, 1.2, 0), float3(1.2, 0.8, 1), float3(2.0, 1.6, 2), float3(2.8, 0.4, 0), float3(3.6, 1.2, 1), float3(4.4, 1.6, 0), float3(4.8, 1.2, 2)
    };
    return streams[i];
}

/// Milliseconds of GPU time around a moment of the recording.
float costAt(float slot) { return 1.36 + 0.34 * hash(slot) + (hash(slot + 71) > 0.95 ? 1.1 : 0) + 0.16 * sin(slot * 0.11); }

/// How much of a pixel a row's marks cover. `p` is from its top left.
float markCoverage(Track t, float2 p, float2 size)
{
    float perSecond = size.x / Seconds, height = size.y - 2 * t.inset, middle = 0.5 * size.y, cover = 0;
    if (t.kind == Input) {
        float slot = floor(p.x / perSecond / 0.2);
        for (float k = slot - 1; k <= slot + 1; k++) {
            if (hash(k) < 0.42 || k < 0) continue;
            float x = round((k * 0.2 + 0.04 * hash(k + 9)) * perSecond), wide = 3 + round(hash(k + 5) * 0.12 * perSecond);
            cover = max(cover, ui.boxCoverage(p - float2(x + 0.5 * wide, middle), float2(wide, height), t.radius));
        }
    }
    if (t.kind == Music) {
        float slot = floor(p.x / 3), at = slot * 3 / perSecond, beat = frac(at / BeatLength);
        float loud = 0.30 + 0.60 * exp(-3.5 * beat) + 0.28 * hash(slot) * (0.6 + 0.4 * sin(at * 2.1));
        cover = ui.boxCoverage(p - float2(slot * 3 + 1, middle), float2(2, max(round(height * saturate(loud)), 2)), 1);
    }
    if (t.kind == Beats) {
        float beat = round(p.x / perSecond / BeatLength), strong = fmod(beat, 4) == 0 ? 1 : 0;
        float tall = strong > 0 ? height : round(height * 0.45);
        cover = ui.boxCoverage(p - float2(round(beat * BeatLength * perSecond) + 1, middle), float2(2, tall), 0) * (strong > 0 ? 1 : 0.6);
    }
    if (t.kind == Streams) {
        for (uint i = 0; i < 7; i++) {
            float3 s = streamAt(i);
            float left = round(s.x * perSecond) + 1, right = round((s.x + s.y) * perSecond) - 1, lane = floor(height / 3);
            float top = t.inset + s.z * lane;
            cover = max(cover, ui.boxCoverage(p - float2(0.5 * (left + right), top + 0.5 * lane), float2(right - left, lane - 2), t.radius));
        }
    }
    if (t.kind == Spawned) {
        float slot = floor(p.x / perSecond / BeatLength), tall = max(round(height * (0.2 + 0.8 * hash(slot + 33))), 3);
        float left = round(slot * BeatLength * perSecond) + 1, wide = round(0.5 * BeatLength * perSecond);
        cover = ui.boxCoverage(p - float2(left + 0.5 * wide, t.inset + height - 0.5 * tall), float2(wide, tall), min(t.radius, 0.5 * tall));
    }
    if (t.kind == FrameTime) {
        float slot = floor(p.x / 4), tall = round(height * costAt(slot) / 4.17);
        cover = ui.boxCoverage(p - float2(slot * 4 + 1.5, t.inset + height - 0.5 * tall), float2(3, tall), 0);
    }
    return cover;
}

colour TrackLook(in Track t, in ui.Box b, in ui.Style s, TrackRow, Pixel px)
{
    float2 size = b.rect.zw, p = 0.5 * size + px.local;
    float perSecond = size.x / Seconds, now = round(Now * perSecond);
    float4 c = float4(b.background);
    if ((t.flags & Grid) != 0) {
        float second = round(round(p.x / perSecond) * perSecond);
        float4 line = Theme.colours[ThemeHairline];
        line.a *= p.x >= second && p.x < second + 1 && second > 0 && second < size.x - 2 && (t.kind != Ruler || p.y > size.y - 6) ? 1 : 0;
        c = ui.over(line, c);
    }
    if (t.kind != Ruler) {
        float4 mark = kit.Palette.tracks[t.kind];
        mark.a *= markCoverage(t, p, size) * (p.x > now ? 0.35 : 1);
        c = ui.over(mark, c);
    }
    if ((t.flags & Playhead) != 0) {
        float4 head = Theme.colours[ThemeAccent];
        float cover = abs(p.x - now - 1) < 1 && ((t.flags & Knob) == 0 || p.y > 0.5 * size.y) ? 1 : 0;
        if ((t.flags & Knob) != 0) cover = max(cover, ui.boxCoverage(p - float2(now + 1, size.y - 9), float2(10, 10), 3));
        head.a *= cover;
        c = ui.over(head, c);
    }
    return c;
}

/// The seconds above the rows, each to the right of its line.
public Entity addRuler(Entity parent, float height, float size, uint colour, uint flags = 7)
{
    Entity ruler = addTrack(parent, Ruler, height, 0, 0, flags);
    cmd.Add(ruler, ui.Stack(ui.Horizontal, 0, 0.5));
    for (uint i = 0; i < uint(Seconds); i++) {
        Text t = makeText("", size);
        textAdd(t, i);
        textAdd(t, " s");
        cmd.SpawnChild(ruler, ui.Label, t, ui.Style(ThemeNone, colour, 0), ui.Box(float2(0, 0), half2(i == 0 ? 0 : 6, 0)), ui.Grow(1));
    }
    return ruler;
}
