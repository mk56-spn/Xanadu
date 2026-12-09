module engine.backdrop_mips;

pool Surface backdropMips[2] { format: rgba16f, size: screen, mips: 7, life: one_frame };

system build_backdrop_mips
    repeat m < 6
    each pixel px in backdropSurf.mip[m + 1]
{
    float4 c = float4(0.0, 0.0, 0.0, 1.0);
}
