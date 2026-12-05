// Each dot a copy of a quad round it, a soft disc in its own hue.
import xanadu;

system dot each row k (in Dot d) in dots
{
    ItemVertex corner(uint c)
    {
        ItemVertex v = item.corner(c);
        float2 offset = (v.uv - 0.5) * d.size;
        v.position = v.rest.position + d.position + offset;
        v.local = offset;
        v.colour = colours.hsv(d.hue, 0.6, 1);
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        float cover = Circle(d.size / 2).filled(f.local, 1);
        merge float4(f.colour.rgb, 0.85 * cover) into frame;
    }
}
