// The timeline without its host: forty marks of every kind laid
// out over four seconds, the bands' speed curves, two polygons, and the keys as pickables, so the IDE runs the stack as
// a tool's timeline would feed it. Only the shader IDE asks for the fixture; the game never compiles it.

/// A row's top and bottom in the marks' pixels.
float2 row(uint r) { return float2(10 + r * 32, 10 + r * 32 + 26); }

Mark mark(uint kind, float from, float to, float2 rows, float4 colour, float width)
{
    Mark m;
    m.place = float4(from, to, rows);
    m.colour = colour;
    m.other = float4(0);
    m.look = uint4(kind, 0, 0, asuint(width));
    return m;
}

const float4 GRID = float4(1, 1, 1, 0.12), KEY = float4(0.95, 0.75, 0.3, 1), BANDS = float4(0.35, 0.7, 1, 0.9),
    BACK = float4(1, 0.4, 0.4, 0.9), BARS = float4(0.5, 0.85, 0.55, 0.85), HEAD = float4(1, 0.3, 0.35, 1);

fixture forty
{
    markCount = 40;
    pickableCount = 16;
    area = float2(800, 240);
    axis = float4(0, 4000, 20, 780);
    panel = float4(0, 0, 800, 240);
    body = float4(20, 10, 780, 240);
    labels = float4(0, 10, 20, 240);
    rows = float4(32, 0, 7, 7);
    pointer = float2(282, 23);
    marks[40];
    curves[4 * SAMPLES];
    points[7];
    pickables[16];
    covered[17];

    /// Mark i: grid lines, keys of the three shapes, bands with curves, step bands, bars, gradients, polygons, a playhead.
    system layMarks each i < 40 writes marks
    {
        Mark m;
        if (i < 9)
            m = mark(LINE, i * 500, 0, float2(4, 236), GRID, 1);
        else if (i < 25)
        {
            uint k = i - 9;
            m = mark(KEY_SQUARE + k % 3, 125 + k * 250, 0, row(0), KEY, 6);
            if (k % 4 == 3)
            {
                m.look.z = OUTLINE;
                m.other.x = 2;
            }
        }
        else if (i < 29)
        {
            uint b = i - 25;
            m = mark(BAND, b * 1000 + 100, b * 1000 + 900, row(1), BANDS, 0);
            m.look.y = b * SAMPLES;
            m.other = BACK;
        }
        else if (i < 31)
            m = mark(STEP_BAND, (i - 29) * 2000 + 200, (i - 29) * 2000 + 1700, row(2), BANDS, 0);
        else if (i < 34)
        {
            uint b = i - 31;
            m = mark(BAR, b * 1300 + 150, b * 1300 + 1050, row(3), BARS, 2);
            m.other.z = 10;
            if (b == 1)
                m.look.z = OUTLINE;
        }
        else if (i < 36)
        {
            m = mark(GRADIENT, (i - 34) * 2000 + 100, (i - 34) * 2000 + 1900, row(4), BARS, 0);
            m.other = float4(0.2, 0.3, 0.9, 0.2);
        }
        else if (i < 38)
        {
            uint p = i - 36;
            m = mark(POLYGON, 1000 + p * 2000, 0, float2(row(5).x + 13, p == 0 ? 3 : 4), KEY, 0);
            m.look.y = p * 3;
        }
        else if (i < 39)
        {
            m = mark(BAR, 3200, 3900, row(5), BARS, 6);
            m.look.z = EDGE_START;
        }
        else
        {
            m = mark(PLAYHEAD, 1700, 0, float2(4, 236), HEAD, 2);
            m.other.x = 9;
        }
        marks[i] = m;
    }

    /// Each band's speed at its samples: a hump, a ramp, a wobble, and one running backwards in its middle.
    system layCurves each i < 4 * SAMPLES writes curves
    {
        uint b = i / SAMPLES;
        float t = float(i % SAMPLES) / (SAMPLES - 1);
        float speed = b == 0 ? sin(t * 3.14159) : b == 1 ? t : b == 2 ? 0.6 + 0.4 * sin(t * 18.85) : cos(t * 6.28318);
        curves[i] = speed;
    }

    /// A triangle, then a diamond, about their anchors.
    system layPoints each i < 7 writes points
    {
        const float2 corners[7] = { float2(-12, 10), float2(12, 10), float2(0, -10),
                                           float2(-12, 0), float2(0, -12), float2(12, 0), float2(0, 12) };
        points[i] = corners[i];
    }

    /// The keys, as the pointer takes them: lane 1, each within 8 pixels, selectable.
    system layPickables each i < 16 writes pickables
    {
        Pickable it;
        float ms = 125 + i * 250;
        it.time = float4(ms, ms, 8, 6);
        it.area = float4(0);
        it.what = uint4(1, 0, SELECTABLE, 0);
        pickables[i] = it;
    }
}
