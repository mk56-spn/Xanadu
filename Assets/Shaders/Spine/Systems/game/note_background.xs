module game.note_background;
use look;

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
