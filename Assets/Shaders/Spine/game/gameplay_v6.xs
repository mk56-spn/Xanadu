module game.gameplay_v6;
use engine.item;
use engine.sound;
use engine.input;
import xanadu.art;

// Gameplay v6 — blank scrolling slate + unobtrusive cream-white 4K BMS scroller:
//   - Song running (夏のミラージュ, 126.115 BPM / 118 ms offset, locked to the audio), R to restart.
//   - Empty dark scrolling space with 3 parallax particle layers.
//   - Plain 4-key BMS-style downward scroller on the right filled with dense deterministic patterns.

// The song comes from data: Assets/ShaderData/game/song.xsd names it in the song catalog.
pool Buffer songPick[1] { type: MusicTrack, rows: 1, file: "game/song" };
const float SongBpm = 126.115;
const float SongOffset = 0.118;

[Default(420.0)] uniform float scrollSpeed;
[Default(920.0)] uniform float noteScroll;

const float DesignHeight = 1080.0;
const float MusicVolume = 0.80;

const float LaneCount = 4.0;
const float LaneWidth = 84.0;
const float ScrollerWidth = LaneCount * LaneWidth;
const float RightMargin = 72.0;
const float NoteInset = 6.0;
const float NoteHalfH = 7.5;
const float JudgementY = 390.0;
const float StepSubdiv = 4.0; // 16th-note grid

const uint ActRestart = 0u;

public tag V6Backdrop;

/// One thread: spawns the full-screen backdrop, binds R to restart, and starts the song.
system gameplay_v6_start
    after sound_begin
    once
{
    list uint state[2];  // 0 started, 1 bg+1
    list float clock[2]; // 0 songTime: the music's own clock

    if (state[0] == 0u || state[1] == 0u) {
        let bg = spawn;
        add V6Backdrop to bg;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to bg;
        add Target(FinalFrame) to bg;
        add DrawOrder(0u) to bg;

        let b0 = spawn;
        add Bind(action: ActRestart, key: KeyR) to b0;

        musicPlaySong(songPick[0], MusicVolume);
        clock[0] = 0.0;
        state[0] = 1u;
        state[1] = bg.id + 1u;
        return;
    }

    clock[0] = musicTime();

    uint input = input_ingest.state[0];
    if (input != 0u && has<Actions>(input - 1u)) {
        Actions a = get<Actions>(input - 1u);
        if (actionPressed(a, ActRestart)) {
            clock[0] = 0.0;
            musicPlaySong(songPick[0], MusicVolume);
        }
    }

    at<DrawRect>(state[1] - 1u)->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
}

/// Paints one infinite parallax layer of circular dust particles scrolling right-to-left.
void paintParticleLayer(
    inout float3 rgb,
    float2 designP,
    float scrollX,
    float parallax,
    float cellSize,
    float density,
    float minRadius,
    float maxRadius,
    float alpha,
    float seed,
    float aa)
{
    float2 p = float2(designP.x + scrollX * parallax, designP.y) / cellSize;
    Tile cell = pattern.tile(p, 1.0);
    float3 h = random3(cell.id + seed);
    if (h.x > density)
        return;

    float radius = lerp(minRadius, maxRadius, h.y);
    float margin = (radius + aa * 2.0) / cellSize;
    float spread = max(0.5 - margin, 0.0);
    float2 center = (h.yz - 0.5) * (2.0 * spread);

    float d = length(cell.local - center) * cellSize;
    float mask = smoothstep(radius + aa, radius - aa, d);
    if (mask <= 0.001)
        return;

    float tint = lerp(0.75, 1.0, h.z);
    rgb = lerp(rgb, float3(tint, tint, min(tint + 0.04, 1.0)), mask * alpha);
}

uint hashU(uint x)
{
    uint h = x * 747796405u + 2891336453u;
    h = ((h >> ((h >> 28u) + 4u)) ^ h) * 277803737u;
    return (h >> 22u) ^ h;
}

/// Deterministic 4K BMS filler chart (streams, stairs, jumps, rolls) for scroll-smoothness testing.
bool bmsHasNote(uint step, uint col)
{
    if (step < 8u) return false;

    uint bar = step / 16u;
    uint m = step % 16u;
    uint phrase = (bar / 2u) % 5u;
    uint h = hashU(step * 17u + 3u);

    if (phrase == 0u) {
        // 8th-note stair pattern with downbeat jumps.
        if ((m & 1u) != 0u) return false;
        uint k = (m / 2u) % 6u;
        uint lane = k < 4u ? k : (6u - k);
        if (col == lane) return true;
        if ((m == 0u || m == 8u) && col == (3u - lane)) return true;
        return false;
    }

    if (phrase == 1u) {
        // Alternating-hand 16th-note stream (zero accidental jacks).
        uint lane = ((step & 1u) == 0u) ? (h & 1u) : (2u + (h & 1u));
        return col == lane;
    }

    if (phrase == 2u) {
        // Jumpstream: 8th stream + quarter-beat jumps + downbeat hand.
        if ((m & 1u) != 0u) return false;
        uint mainLane = ((m / 2u) & 1u) == 0u ? (h & 1u) : (2u + (h & 1u));
        if (col == mainLane) return true;
        if ((m % 4u) == 0u) {
            uint jumpLane = (mainLane < 2u) ? (2u + ((h >> 3u) & 1u)) : ((h >> 3u) & 1u);
            if (col == jumpLane) return true;
        }
        if (m == 0u && col == ((mainLane + 1u) & 3u)) return true;
        return false;
    }

    if (phrase == 3u) {
        // 16th-note rolls sweeping left-to-right then right-to-left, short breath at bar end.
        if (m >= 14u) return false;
        uint lane = (m < 8u) ? (m & 3u) : (3u - (m & 3u));
        return col == lane;
    }

    // Phrase 4: syncopated 8ths + 16th bursts and jumps.
    bool active = ((m & 1u) == 0u) || (m == 3u || m == 7u || m == 11u || m == 13u);
    if (!active) return false;
    uint lane = ((step & 1u) == 0u) ? (h & 1u) : (2u + (h & 1u));
    if (col == lane) return true;
    if ((m == 0u || m == 6u || m == 12u) && col == (3u - lane)) return true;
    return false;
}

/// Composites the unobtrusive flat cream-white 4K BMS scroller along the right side of the frame.
void paintBmsScroller(inout float3 rgb, float2 designP, float halfScreenW, float songTime, float aa)
{
    float leftEdge = halfScreenW - RightMargin - ScrollerWidth;
    float laneX = designP.x - leftEdge;
    if (laneX < -aa || laneX > ScrollerWidth + aa)
        return;

    float3 cream = float3(0.93, 0.90, 0.82);
    float inBox = smoothstep(-aa, aa, laneX) * smoothstep(ScrollerWidth + aa, ScrollerWidth - aa, laneX);

    // Subtle dark veil so notes read cleanly over the scrolling background particles.
    rgb = lerp(rgb, float3(0.05, 0.05, 0.06), inBox * 0.42);

    float colPos = clamp(laneX / LaneWidth, 0.0, LaneCount - 1e-4);
    uint col = min(uint(floor(colPos)), 3u);
    float inLaneX = laneX - float(col) * LaneWidth;
    float distEdge = min(abs(laneX), abs(ScrollerWidth - laneX));
    float distDiv = min(inLaneX, LaneWidth - inLaneX);

    float borderMask = smoothstep(1.1 + aa, 1.1 - aa, distEdge);
    float divMask = smoothstep(0.6 + aa, 0.6 - aa, distDiv) * inBox;
    rgb = lerp(rgb, cream, max(borderMask * 0.22, divMask * 0.09));

    float bps = SongBpm / 60.0;
    float scroll = max(noteScroll, 120.0);

    if (designP.y <= JudgementY + aa && inBox > 0.001) {
        float tAtPx = songTime + (JudgementY - designP.y) / scroll;
        float beatAtPx = tAtPx * bps;

        // Faint measure lines (every 4 beats).
        float barIdx = round(beatAtPx * 0.25);
        if (barIdx >= 0.0) {
            float yBar = JudgementY - ((barIdx * 4.0) / bps - songTime) * scroll;
            float barMask = smoothstep(0.75 + aa, 0.75 - aa, abs(designP.y - yBar));
            rgb = lerp(rgb, cream, barMask * inBox * 0.12);
        }

        // Flat cream-white BMS note bars (bottom edge lands flush on JudgementY).
        float xMask = smoothstep(NoteInset - aa, NoteInset + aa, inLaneX)
                    * smoothstep(LaneWidth - NoteInset + aa, LaneWidth - NoteInset - aa, inLaneX);
        float clipMask = smoothstep(JudgementY + aa, JudgementY - aa, designP.y);

        if (xMask > 0.001 && clipMask > 0.001) {
            float stepF = beatAtPx * StepSubdiv;
            int sCenter = int(floor(stepF + 0.5));
            float noteMask = 0.0;

            for (int ds = -1; ds <= 1; ds++) {
                int si = sCenter + ds;
                if (si < 8) continue;
                if (!bmsHasNote(uint(si), col)) continue;

                float tNote = (float(si) / StepSubdiv) / bps;
                float yCenter = JudgementY - (tNote - songTime) * scroll - NoteHalfH;
                float yMask = smoothstep(NoteHalfH + aa, NoteHalfH - aa, abs(designP.y - yCenter));
                noteMask = max(noteMask, yMask);
            }

            rgb = lerp(rgb, cream, noteMask * xMask * clipMask * 0.84);
        }
    }

    // Flat judgement line across all 4 lanes.
    float judgeMask = smoothstep(1.5 + aa, 1.5 - aa, abs(designP.y - JudgementY));
    rgb = lerp(rgb, cream, judgeMask * inBox * 0.55);
}

/// Empty dark scrolling backdrop with multi-depth particles + flat cream-white 4K BMS scroller.
system gameplay_v6_backdrop_look
    each fragment px of entity e with V6Backdrop
{
    ItemInput i = itemInput(px);
    float scale = max(screenSize.y / DesignHeight, 1e-4);
    float2 designP = (i.uv * screenSize - screenSize * 0.5) / scale;
    float scrollX = gameplay_v6_start.clock[0] * scrollSpeed;
    float songTime = gameplay_v6_start.clock[0] - SongOffset;
    float aa = 1.0 / scale;

    float3 rgb = float3(0.09, 0.09, 0.11);

    // Far, mid, and 1:1 foreground particles so scroll speed and depth read cleanly.
    paintParticleLayer(rgb, designP, scrollX, 0.25, 130.0, 0.55, 1.4, 2.6, 0.20, 11.0, aa * 1.25);
    paintParticleLayer(rgb, designP, scrollX, 0.55, 200.0, 0.50, 2.2, 4.0, 0.36, 37.0, aa * 1.25);
    paintParticleLayer(rgb, designP, scrollX, 1.00, 300.0, 0.45, 3.2, 5.8, 0.58, 73.0, aa * 1.25);

    float halfScreenW = (screenSize.x / scale) * 0.5;
    paintBmsScroller(rgb, designP, halfScreenW, songTime, aa);

    merge float4(rgb, 1.0) into e.target with blend mix;
}
