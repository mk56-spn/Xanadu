// Letters that move on their own: a quad for each character of a Text (a mesh draw), each one
// placed, turned and coloured by itself, its fragment drawing that one character.
import xanadu;

const float HEIGHT = 170;
const uint PLACES = 20;                   // as many as a Text holds

Text words() => text("WAVY LETTERS ").appended(uint(time) % 1000);

system letters launch grid(PLACES, 1) cell c each meshlet m (mesh.Quad)
{
    Text t = words();
    uint i = c.index;
    float phase = time * 3 - float(i) * 0.5;
    mesh.Quad quad = i >= t.count
        ? mesh.Quad(float2(0))
        : mesh.Quad(t.letterBox(HEIGHT)).rotated(cos(phase) * 0.25).moved(t.letterAt(i, HEIGHT) + float2(0, sin(phase) * 50));
    m = m.shaped(quad);
    raster m

    each fragment ItemInput f
    {
        Letter letter = Letter(words(), c.index, HEIGHT);
        float d = letter.distance(f.local);
        colour tint = colours.oklch(0.8, 0.15, frac(float(c.index) / 13));
        float fill = sdf.filled(d);
        float rim = sdf.filled(d - 7);
        // A dark rim round each letter, so one passing over another still reads.
        merge float4(lerp(float3(0.05, 0.06, 0.1), tint.rgb, fill), rim) into frame with blend mix;
    }
}
