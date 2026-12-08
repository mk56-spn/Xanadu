module game.hit_bar;
use look;

// A bar of light up and down the field through a note just hit, so the hit lands with some weight: the note's colour,
// soft at its sides, a white core at first. It narrows and fades fast: a beat struck, not a light left on. The game
// draws one quad per hit, a column centred on the note as wide as the bar starts, and hands it the note's hit from the
// chart: how long ago it was hit and its colour.
public component HitBar {
    /// Seconds since the note was hit; below 0 while it hasn't been.
    float since = -1;
    /// The note's colour.
    float4 colour = float4(1, 1, 1, 1);
}

/// How long a bar lasts (seconds).
public const float HitBarLife = 0.26;
