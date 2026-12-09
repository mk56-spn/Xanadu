module learn.new_shader;
import xanadu.art;

// A first look. First what an entity wearing it holds: a component, plain data the CPU writes through GpuBridge (or a
// system spawns on the GPU). Then its look, what each of its pixels shows, which reads this component; any entity
// with a DrawRect and a NewShader shows it.
public component NewShader {
    /// The blob's colour; a field's value after `=` is what it holds until something sets it.
    float4 tint = float4(1, 0.84, 0, 1);
}

// A look runs on every pixel of every entity wearing its component (`in NewShader k`) and merges a colour into the
// entity's target. `itemInput(px)` hands it the pixel as the library knows it: uv 0..1 across the rect, `canvas` the
// rect's size and this pixel's place from its middle, and `time` in seconds.
system new_shader_look
    each fragment px of entity e (in NewShader k)
{
    ItemInput i = itemInput(px);
    colour sky = lerp(colours.midnightBlue, colours.darkSlateBlue, i.uv.y);
    let blob = Circle(120 + 20 * sin(time * 2));
    merge lerp(sky, k.tint, blob.filled(i.canvas.centred, 2)) into e.target with blend mix;
}
