// shade runs on every pixel of the item and returns its colour. A stack is every .slang file in its
// folder, read as one: add files for its other parts, and a void graph() to run passes and draws.
import xanadu;

[Default(colours.gold)] uniform colour tint;

float4 shade(ItemInput i, Canvas canvas)
{
    colour sky = lerp(colours.midnightBlue, colours.darkSlateBlue, i.uv.y);
    let blob = Circle(120 + 20 * sin(time * 2));
    return lerp(sky, tint, blob.filled(canvas.centred, 2));
}
