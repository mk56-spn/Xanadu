module game.note_background;
use engine.item;
import xanadu.art;

// Rows of music notes drifting across a dark gradient, black unless tinted. The notes are font glyphs, rasterised into
// the `notes` strip (one square cell per glyph, a bindless texture). Each layer is a grid of square cells; a row of
// cells slides sideways at its own speed and each cell holds at most one note of its own size and tilt.
public component NoteBackground {
    /// The glyph strip, as a bindless texture index, and how many cells it holds.
    uint notes;
    int glyphCount = 2;
    float aspect = 1.7778;
    /// Divides the cell count: a small frame wants a few big notes, not many tiny ones.
    float zoom = 1;
    float speed = 1;
    /// How loud the music is for each layer, far to near: the far notes follow the bass and the near ones the treble.
    /// Zero when nothing is playing.
    float4 energy;
    /// 1 while music drives the notes, 0 when nothing is playing. Driven notes all but vanish as their layer goes
    /// quiet; undriven ones keep their look.
    float reactive;
    float4 noteColour = float4(0.96, 0.77, 0.26, 1);
    float4 topColour = float4(0, 0, 0, 1);
    float4 bottomColour = float4(0, 0, 0, 1);
    /// A soft halo that follows each note's outline, in this colour; zero glow leaves the notes bare and skips the
    /// extra samples.
    float4 glowColour = float4(1, 0.72, 0.2, 1);
    float glow;
}

/// How far the halo spreads past the ink, as a share of the note's size. The strip leaves a tenth of a cell clear on
/// each side, so this stays inside it.
public const float NoteGlowReach = 0.09;

/// One glyph of the strip placed in its cell: its box's size, turn and offset (cell units).
struct NoteGlyph
{
    uint strip;
    int cells;
    int cell;
    float size;
    float turn;
    float2 offset;

    /// Where `p` (cell units from the cell's middle) falls in its box: 0..1 across it.
    float2 boxAt(float2 p) { return rotate(p - offset, -turn) / size + 0.5; }

    /// Its ink's alpha at a point of its box, from mip `lod`; none outside it.
    float inkInBox(float2 q, float lod)
    {
        if (any(q < 0.0) || any(q > 1.0))
            return 0.0;
        return sampleTextureLod(strip, float2((q.x + float(cell)) / float(cells), q.y), lod).a;
    }

    float filled(float2 p) { return inkInBox(boxAt(p), 0.0); }

    /// A soft glow hugging its ink's outline, reaching `reach` past it: a centre and two rings of eight samples from
    /// a blurrier mip.
    float haloed(float2 p, float reach)
    {
        float2 q = boxAt(p);
        float spread = reach / size;
        if (any(q < -spread) || any(q > 1.0 + spread))
            return 0.0;
        float sum = inkInBox(q, 3.0) * 2.0;
        float weight = 2.0;
        for (int k = 0; k < 8; k++)
        {
            float2 direction = rotate(float2(1.0, 0.0), float(k) * TAU / 8.0);
            sum += inkInBox(q + direction * spread * 0.5, 3.0) * 1.5;
            sum += inkInBox(q + direction * spread, 3.0);
            weight += 2.5;
        }
        return sum / weight;
    }
}

/// Paints one layer of notes, if one is at uv: its halo first, added like light, then its ink, both by `weight`.
/// `rows` cells span the screen's height, so a smaller number means bigger, nearer notes.
void paintNotes(NoteBackground b, inout colour c, float2 uv, float rows, float drift, float seed, float pulse, float weight)
{
    float2 p = float2(uv.x * b.aspect, uv.y) * (rows / b.zoom);

    // Every row of cells moves at its own speed, rightwards.
    float rowSpeed = drift * (0.6 + 0.8 * random(float2(round(p.y), seed)));
    p.x -= time * b.speed * rowSpeed;

    Tile cell = pattern.tile(p, 1.0);
    float3 h = random3(cell.id + seed);
    if (h.x > 0.4)
        return;

    // Loud passages swell the notes, up to the edge of their cell; each is tilted, scattered inside its cell, and
    // bobs gently.
    float size = min(lerp(0.35, 0.9, h.y) * (1.0 + 0.4 * pulse), 0.98);
    float2 offset = (h.yz - 0.5) * (1.0 - size) * 0.6;
    offset.y += sin(time * b.speed * 0.8 + h.x * 40.0) * 0.04;
    NoteGlyph note = { b.notes, b.glyphCount, int(mod(floor(h.x * 100.0), float(b.glyphCount))), size, (h.z - 0.5) * 0.9, offset };

    float presence = lerp(1.0, 0.03 + 0.97 * smoothstep(0.0, 0.5, pulse), b.reactive);
    float strength = presence * (1.0 + 1.0 * pulse);
    float amount = strength * weight;
    if (b.glow > 0.0)
        c.paint(note.haloed(cell.local, NoteGlowReach * size) * amount * b.glow, b.glowColour, blend.add);
    c.paint(note.filled(cell.local) * amount, b.noteColour);
}

system note_background_look
    each fragment px of entity e (in NoteBackground b)
{
    ItemInput i = itemInput(px);
    colour c = Linear.vertical(i.canvas.size.y).coloured(b.topColour, b.bottomColour);

    // Far layers first, so the near, large notes sit on top and glow brighter.
    paintNotes(b, c, i.uv, 14.0, 0.12, 3.0, b.energy.x, 0.12);
    paintNotes(b, c, i.uv, 9.0, 0.2, 11.0, b.energy.y, 0.18);
    paintNotes(b, c, i.uv, 5.5, 0.32, 23.0, b.energy.z, 0.28);
    paintNotes(b, c, i.uv, 3.0, 0.5, 37.0, b.energy.w, 0.4);

    merge float4(c.rgb, 1.0) into e.target with blend mix;
}
