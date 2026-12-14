// Visual clock-stability timeline: a crisp scrolling ruler and rhythm track moving left at `speed`.
// Run in the shader tool with `--song` to watch the audio clock drive the timeline directly;
// any micro-stutter, staircase jump, or jitter shows up immediately on the fine ticks and notes.
import xanadu;

[Default(1)] uniform float speed;

float lineMask(float dist, float halfWidth, float aa)
{
    return 1.0 - smoothstep(halfWidth - aa, halfWidth + aa, abs(dist));
}

float4 shade(ItemInput i, Canvas canvas)
{
    float2 p = canvas.centred;
    float2 halfSize = canvas.size * 0.5;
    float pxPerSec = max(120.0, canvas.size.x * 0.35 * max(0.05, speed));
    float tAtX = time + p.x / pxPerSec;

    // Dark neutral slate background so bright ticks have maximum contrast.
    colour c = lerp(float4(0.05, 0.06, 0.09, 1.0), float4(0.08, 0.10, 0.14, 1.0), i.uv.y);

    // Subtle horizontal track band across the middle.
    float trackHalfH = halfSize.y * 0.42;
    float inTrack = 1.0 - smoothstep(trackHalfH - 1.5, trackHalfH + 1.5, abs(p.y));
    c.rgb = lerp(c.rgb, float3(0.09, 0.11, 0.16), inTrack * 0.85);

    // Top and bottom borders of the timeline band.
    float border = max(lineMask(p.y - trackHalfH, 1.0, 1.0), lineMask(p.y + trackHalfH, 1.0, 1.0));
    c.rgb = lerp(c.rgb, float3(0.24, 0.29, 0.38), border);

    // Fine 1/16th-second ticks (bottom rail — immediately reveals micro-stutter or stepping).
    float sub16 = (frac(tAtX * 16.0 + 0.5) - 0.5) * (pxPerSec / 16.0);
    float fineZone = smoothstep(trackHalfH - 22.0, trackHalfH - 20.0, p.y) * inTrack;
    c.rgb = lerp(c.rgb, float3(0.28, 0.34, 0.44), lineMask(sub16, 0.75, 0.75) * fineZone);

    // Quarter-second ticks (0.25s).
    float qTick = (frac(tAtX * 4.0 + 0.5) - 0.5) * (pxPerSec * 0.25);
    float qZone = 1.0 - smoothstep(trackHalfH * 0.55 - 1.0, trackHalfH * 0.55 + 1.0, abs(p.y));
    c.rgb = lerp(c.rgb, float3(0.36, 0.45, 0.58), lineMask(qTick, 1.0, 0.9) * qZone);

    // Major 1.0-second bars spanning the whole track.
    float majorTick = (frac(tAtX + 0.5) - 0.5) * pxPerSec;
    float majorLine = lineMask(majorTick, 1.6, 1.0) * inTrack;
    c.rgb = lerp(c.rgb, float3(0.82, 0.92, 1.0), majorLine);

    // Scrolling rhythm-game "notes" every 0.5 seconds along the centerline.
    float noteDx = (frac(tAtX * 2.0 + 0.5) - 0.5) * (pxPerSec * 0.5);
    float noteHalfW = 7.0;
    float noteHalfH = trackHalfH * 0.30;
    float2 q = abs(float2(noteDx, p.y)) - float2(noteHalfW, noteHalfH);
    float noteSdf = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - 4.0;
    float noteFill = 1.0 - smoothstep(-1.0, 1.0, noteSdf);
    float noteGlow = exp(-max(0.0, noteSdf) * 0.14) * 0.35;
    float3 noteCol = float3(0.22, 0.85, 1.0);
    c.rgb += noteCol * noteGlow * inTrack;
    c.rgb = lerp(c.rgb, noteCol, noteFill);

    // Fixed center judgement line (x = 0) with a brief pulse whenever a 0.5s note crosses it.
    float hitPhase = frac(time * 2.0);
    float hitPulse = exp(-hitPhase * 12.0);
    float judgeCore = lineMask(p.x, 1.75, 1.0) * inTrack;
    float judgeHalo = exp(-abs(p.x) * 0.06) * (0.22 + 0.45 * hitPulse) * inTrack;
    float3 judgeCol = float3(1.0, 0.78, 0.25);
    c.rgb += judgeCol * judgeHalo;
    c.rgb = lerp(c.rgb, judgeCol, judgeCore);

    // Smooth reference phase wave below the track for continuous sub-pixel motion inspection.
    float waveCenterY = trackHalfH + (halfSize.y - trackHalfH) * 0.5;
    float waveAmp = (halfSize.y - trackHalfH) * 0.24;
    float waveY = waveCenterY + sin(tAtX * TAU * 2.0) * waveAmp;
    float waveLine = lineMask(p.y - waveY, 1.4, 1.0);
    c.rgb = lerp(c.rgb, float3(0.45, 0.95, 0.65), waveLine);

    return float4(c.rgb, 1.0);
}
