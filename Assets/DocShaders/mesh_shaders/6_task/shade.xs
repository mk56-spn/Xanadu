import xanadu;

// How many stars a cell gets: none while the wave crosses it, else one, two or three.
// count asks this for every cell before any meshlet runs (a task stage), and 0
// skips the cell.
uint starsIn(Cell c)
{
    float wave = frac((time * 1.5 - float(c.at.x) - 0.5 * float(c.at.y)) / 10.0);
    return wave < 0.3 ? 0 : 1 + c.index % 3;
}

// m.nth says which of a cell's stars this is: the first sits in the middle, the
// others ring round it, each a third of the way on.
system star launch grid(8, 6) cell c count starsIn(c) each meshlet m (mesh.Star<6>)
{
    float2 middle = c.middle;
    if (m.nth > 0)
    {
        float around = float(m.nth) * TAU / 3.0 + time;
        middle += 0.22 * c.shorter * float2(cos(around), sin(around));
    }

    float reach = (m.nth == 0 ? 0.3 : 0.16) * c.shorter;
    m = m.shaped(mesh.Star<6>(reach, 0.45)
        .rotated(time)
        .moved(middle)
        .coloured(colours.hue(float(c.index) / 48.0 + 0.1 * float(m.nth))));
    raster m

    each fragment ItemInput f
    {
        merge f.colour into frame;
    }
}
