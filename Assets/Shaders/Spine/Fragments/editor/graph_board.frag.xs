module editor.graph_board.frag;
use editor.graph_board;

/// Pixels a second a dot travels, and the room between two dots, at zoom 1.
const float BoardDotSpeed = 140;
const float BoardDotApart = 110;

/// A dot's radius, and how far its faint glow reaches past it, at zoom 1.
const float BoardDot = 4;
const float BoardDotGlow = 2;

/// Where along its wire the dot nearest distance `s` is, for dots moving towards larger `s`.
float boardNearestDot(float s, float zoom)
{
    float apart = BoardDotApart * zoom;
    float phase = (s - time * BoardDotSpeed * zoom) / apart;
    return s - (frac(phase + 0.5) - 0.5) * apart;
}

system board_wire_look
    each fragment px of entity e (in BoardWires b, in DynamicMesh mesh)
{
    BoardWire w = mesh.at<BoardWire>(px.primId);
    float zoom = b.zoom;
    float run = distance(w.a, w.b);
    float x = px.local.x;
    // Round at both ends, so the pieces of a bent wire join.
    float d = distance(float2(clamp(x, 0.0, run), 0.0), px.local);
    float s = w.along + clamp(x, 0.0, run);
    float core = saturate(1.5 * zoom + 0.5 - d);
    float3 tone = lerp(w.from.rgb, w.to.rgb, w.total > 0.0 ? saturate(s / w.total) : 0.0);

    // The dot nearest here, drawn by the piece its centre is on (its quad reaches past its ends for the rest).
    float dot = 1e9;
    float ahead = boardNearestDot(w.along + x, zoom) - w.along;
    if (ahead >= 0.0 && ahead < run)
        dot = distance(px.local, float2(ahead, 0.0));
    if (w.both > 0.5)
    {
        float back = w.total - boardNearestDot(w.total - (w.along + x), zoom) - w.along;
        if (back >= 0.0 && back < run)
            dot = min(dot, distance(px.local, float2(back, 0.0)));
    }
    float r = BoardDot * zoom;
    float disc = saturate(r + 0.5 - dot);
    float glow = 0.12 * exp(-max(dot - r, 0.0) / (BoardDotGlow * zoom));
    float3 bright = lerp(tone, float3(1.0, 1.0, 1.0), 0.5);
    float3 rgb = lerp(tone, bright, saturate(disc + glow));
    merge float4(rgb, saturate(max(max(core, disc), glow))) into e.target with blend mix;
}
