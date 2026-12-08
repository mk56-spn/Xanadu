module game.sdf;
use look;

// The general purpose shape: one shape picked from a list, filled, outlined, with a blurred copy underneath (a drop
// shadow, or a glow with no offset and a bright colour). Draw it on a quad with room for the outline and the shadow.
// Sizes are item units, made screen pixels with `unit`.
//
// `shape` picks the shape (by name in the editor); `params` mean different things per shape (unused ones are
// ignored). Width and height come from `size`.
//   0 circle      x: -
//   1 box         x: corner radius
//   2 ellipse     x: -
//   3 triangle    x: -
//   4 polygon     x: sides
//   5 star        x: points   y: sharpness (0..1)
//   6 rhombus     x: -
//   7 cross       x: arm thickness (0..1 of its span)   y: corner radius
//   8 heart       x: -
//   9 ring        x: thickness   y: gap (0..1, open at the bottom)
//  10 moon        x: bite (0..1)   y: bite offset (0..1)
//  11 squircle    x: power (2 = ellipse, higher = squarer)
//  12 egg         x: tip (0..1)
//  13 pie         x: opening (0..1 of a turn)
//  14 trapezoid   x: top width (0..1 of the bottom)
//  15 vesica      x: thinness (0..1)
public component SdfShape {
    /// Which shape, by its number in the list above.
    float shape = 1;
    /// Width and height (item units).
    float2 size = float2(160, 110);
    /// The shape's own numbers (see the list at the top).
    float4 params = float4(24, 0.6, 0, 0);
    /// Turned by this many degrees, clockwise.
    float turn = 0;
    /// Grows (above 0) or shrinks the shape by this much (item units); rounds sharp corners as it grows.
    float grow = 0;
    /// The fill's colour; alpha 0 for an outline only.
    float4 fill = float4(0.35, 0.6, 1, 1);
    float4 outline = float4(1, 1, 1, 1);
    /// The outline's width (item units, 0 for none) and where it sits: 0 inside the edge, 0.5 on it, 1 outside.
    float2 outlineWidth = float2(6, 0.5);
    /// The blurred copy's colour: dark for a shadow, bright for a glow.
    float4 shadow = float4(0, 0, 0, 0.55);
    /// The blurred copy's offset (item units, y down).
    float2 shadowOffset = float2(10, 14);
    /// How far the blurred copy blurs (item units) and how much it grows first.
    float2 shadowBlur = float2(18, 0);
}
