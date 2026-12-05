import xanadu;

// A mesh shader makes its own corners and triangles: no grid, no vertex buffer.
// A meshlet is one workgroup: threads 0, 1 and 2 each place one corner of a triangle.
// A corner starts on the middle of the rectangle; place(uv) puts it on the
// rectangle, uv 0..1 across.
system triangle each meshlet m (3 corners, 1 triangle)
{
    // Pixels from the middle of the rectangle, y down.
    float2 place = m.thread == 0 ? float2(0, -110)
                 : m.thread == 1 ? float2(95, 80)
                 : float2(-95, 80);
    m.place(float2(0.5) + place / m.corner.rest.size);

    // Triangle 0 joins corners 0, 1 and 2; the stage takes thread 0's.
    m.triangle = uint3(0, 1, 2);
    raster m

    each fragment ItemInput f
    {
        merge colours.gold into frame;
    }
}
