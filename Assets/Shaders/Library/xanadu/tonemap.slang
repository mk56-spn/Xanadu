// xanadu.tonemap: bright colour (past 1) brought back into what a screen shows, as filters and flares hand it
// on. Pure functions: the old stage's filters export it, and the Spine imports it (Docs/xslang/spine.md §8).
module tonemap;
import xanadu.math;
import xanadu.colour;
import xanadu.colours;

/// Bringing light brighter than white back into 0..1 the way film and cameras do, instead of
/// clipping it flat. Each takes linear light (add glows up in it, as bright as they like) and
/// gives a colour for the screen, sRGB-encoded, alpha kept:
///
///     colour hdr = colours.navy.linearised();
///     hdr.rgb += glow * 6;                        // far past white
///     return tonemap.aces(hdr);
public namespace tonemap
{
    /// Reinhard's x / (1 + x): soft, never quite white, a little flat.
    public colour reinhard(colour hdr) => colour(colours.toSrgb(hdr.rgb / (1.0 + hdr.rgb)), hdr.a);

    /// Reinhard's with a `white`: light that bright lands on white, and brighter clips.
    public colour reinhard(colour hdr, float white)
    {
        float3 x = hdr.rgb;
        return colour(colours.toSrgb(x * (1.0 + x / (white * white)) / (1.0 + x)), hdr.a);
    }

    /// Narkowicz's quick fit of the ACES film curve: punchy, saturated highlights. The usual pick.
    public colour aces(colour hdr)
    {
        float3 x = hdr.rgb * 0.6;
        return colour(colours.toSrgb(saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14))), hdr.a);
    }

    /// Stephen Hill's closer ACES fit (with its colour matrices): bright colours drift towards
    /// white as real film's do.
    public colour acesFitted(colour hdr)
    {
        float3 v = hdr.rgb;
        v = float3(dot(v, float3(0.59719, 0.35458, 0.04823)), dot(v, float3(0.07600, 0.90834, 0.01566)), dot(v, float3(0.02840, 0.13383, 0.83777)));
        v = (v * (v + 0.0245786) - 0.000090537) / (v * (0.983729 * v + 0.4329510) + 0.238081);
        v = float3(dot(v, float3(1.60475, -0.53108, -0.07367)), dot(v, float3(-0.10208, 1.10813, -0.00605)), dot(v, float3(-0.00327, -0.07276, 1.07602)));
        return colour(colours.toSrgb(saturate(v)), hdr.a);
    }

    /// @hidden
    public float3 hableCurve(float3 x)
    {
        const float A = 0.15, B = 0.50, C = 0.10, D = 0.20, E = 0.02, F = 0.30;
        return ((x * (A * x + C * B) + D * E) / (x * (A * x + B) + D * F)) - E / F;
    }

    /// John Hable's Uncharted 2 filmic curve: gentle toe and shoulder, a soft cinematic look.
    public colour filmic(colour hdr)
    {
        float3 v = hableCurve(hdr.rgb * 2.0) / hableCurve(float3(11.2));
        return colour(colours.toSrgb(saturate(v)), hdr.a);
    }

    /// AgX (Troy Sobotka's, Benjamin Wrensch's fit): the most natural of them; very bright
    /// colours fade towards white instead of skewing in hue (Blender's default).
    public colour agx(colour hdr)
    {
        float3 v = max(hdr.rgb, 1e-10);
        v = float3(dot(v, float3(0.842479062253094, 0.0784335999999992, 0.0792237451477643)),
                   dot(v, float3(0.0423282422610123, 0.878468636469772, 0.0791661274605434)),
                   dot(v, float3(0.0423756549057051, 0.0784336, 0.879142973793104)));
        const float lo = -12.47393, hi = 4.026069;
        v = (clamp(log2(v), lo, hi) - lo) / (hi - lo);
        float3 x2 = v * v, x4 = x2 * x2;
        v = 15.5 * x4 * x2 - 40.14 * x4 * v + 31.96 * x4 - 6.868 * x2 * v + 0.4298 * x2 + 0.1191 * v - 0.00232;
        v = float3(dot(v, float3(1.19687900512017, -0.0980208811401368, -0.0990297440797205)),
                   dot(v, float3(-0.0528968517574562, 1.15190312990417, -0.0989611768448433)),
                   dot(v, float3(-0.0529716355144438, -0.0980434501171241, 1.15107367264116)));
        return colour(saturate(v), hdr.a);
    }
}
