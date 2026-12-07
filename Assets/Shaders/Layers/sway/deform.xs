import xanadu;

ItemVertex deform(ItemVertex v)
{
    float seed = random(float2(floor(v.uv.x), xif_seed));
    // The top swings out and dips a little as it goes over: bending, not sliding.
    v.windBend(seed, sway_wind.y, sway_wind.z, sway_wind.x, unit);
    return v;
}
