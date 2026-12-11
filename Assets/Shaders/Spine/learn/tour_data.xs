module learn.tour_data;
use engine.input;
import xanadu.art;

// Data that outlives a run: a `pool Buffer` is a kept GPU buffer every system reaches by its name, and one that names
// a `file` is filled from Assets/ShaderData/<file>.xsd whenever the plan loads. Drag on the preview to paint; DATA in
// the toolbar saves the buffer as the GPU holds it, and the next load (or RESET) paints it back.
const uint PaintWide = 160u;
const uint PaintHigh = 90u;

// One slot of PaintWide * PaintHigh rows: how much paint each cell holds, 0..1.
pool Buffer paint[1] { type: float, rows: 14400, file: "learn/tour_data" };

public tag TourData;

/// One thread: the first frame makes the canvas, every frame it covers the target.
system tour_data_start
    once
{
    list uint state[1];   // the canvas's id + 1
    if (state[0] == 0u) {
        let canvas = spawn;
        add TourData to canvas;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to canvas;
        add Target(FinalFrame) to canvas;
        state[0] = canvas.id + 1u;
        return;
    }
    at<DrawRect>(state[0] - 1u)->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
}

/// While the left button is held, paint goes into the cells round the pointer; the right button wipes them.
system tour_data_brush
    each entity e (in Pointer p)
{
    if ((p.held & 3u) == 0u) return;
    float wipe = (p.held & 2u) != 0u ? -1.0 : 1.0;
    float2 cell = p.at / screenSize * float2(PaintWide, PaintHigh);
    for (int y = -3; y <= 3; y++)
        for (int x = -3; x <= 3; x++) {
            int2 c = int2(cell) + int2(x, y);
            if (c.x < 0 || c.y < 0 || c.x >= int(PaintWide) || c.y >= int(PaintHigh)) continue;
            float near = saturate(1.0 - length(float2(c) + 0.5 - cell) / 3.5);
            uint i = uint(c.y) * PaintWide + uint(c.x);
            paint[i] = saturate(paint[i] + wipe * near * 0.15);
        }
}

system tour_data_look
    each fragment px of entity e with TourData
{
    ItemInput i = itemInput(px);
    uint2 c = min(uint2(i.uv * float2(PaintWide, PaintHigh)), uint2(PaintWide - 1u, PaintHigh - 1u));
    float amount = paint[c.y * PaintWide + c.x];
    colour ground = lerp(colours.midnightBlue, colours.darkSlateBlue, i.uv.y);
    merge lerp(ground, colours.inferno(amount), smoothstep(0.0, 0.2, amount)) into e.target with blend mix;
}
