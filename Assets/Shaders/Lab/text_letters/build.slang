// Letters that move on their own: a quad for each character of a Text (a mesh draw), each one
// placed, turned and coloured by itself, its shade drawing that one character.
import xanadu;

static const float HEIGHT = 170;
static const uint PLACES = 20;                   // as many as a Text holds

Text words() => text("WAVY LETTERS ").appended(uint(time) % 1000);

[MeshDraw(each: grid(PLACES, 1), shade: ink, blend: mix)]
mesh.Quad letters(Cell c)
{
    Text t = words();
    uint i = c.index;
    if (i >= t.count)
        return mesh.Quad(float2(0));
    float phase = time * 3 - float(i) * 0.5;
    return mesh.Quad(t.letterBox(HEIGHT))
        .rotated(cos(phase) * 0.25)
        .moved(t.letterAt(i, HEIGHT) + float2(0, sin(phase) * 50));
}

float4 ink(ItemInput i)
{
    Letter letter = Letter(words(), copy, HEIGHT);
    float d = letter.distance(i.local);
    colour c = colours.oklch(0.8, 0.15, frac(float(copy) / 13));
    float fill = sdf.filled(d);
    float rim = sdf.filled(d - 7);
    // A dark rim round each letter, so one passing over another still reads.
    return float4(lerp(float3(0.05, 0.06, 0.1), c.rgb, fill), rim);
}

void graph() { letters(frame); }
