import xanadu;

ItemVertex deform(ItemVertex v)
{
    float seed = random(float2(floor(v.uv.x), xif_seed));
    // The tip swings out and dips a little as it goes over: a stalk bending, not sliding.
    v.windBend(seed, grass_wind.y, grass_wind.z, grass_wind.x, unit);
    return v;
}
