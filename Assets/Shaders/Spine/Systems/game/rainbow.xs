module game.rainbow;
use look;

// Cycles the item's hue over time, independent of its own colour: the item's picture (a bindless texture) with its
// colours turned round the wheel.
public component Rainbow {
    /// Turns of the wheel a second.
    float speed = 1;
    /// The item's picture, as a bindless texture index (0: none, white).
    uint picture;
}
