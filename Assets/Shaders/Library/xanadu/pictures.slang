// xanadu.pictures: something to read colours from (the screen drawn so far, the item's own texture, any texture),
// read several times to give one colour: blurred, sharpened, pixelated, split into colour fringes…
//
//     let behind = pictures.screen();
//     colour c = behind.blurred(i.screenUv, 12);                  // frosted glass
//     colour crt = behind.aberrated(filter.curved(i.screenUv, 0.1), 3);
//
// Points on a picture are its uv (0..1 across); sizes are in its pixels. It reads the old stage's screen and item
// textures, so only old stacks import it; the filters on a point or a uv are xanadu.filter's, which it exports.
module pictures;
import xanadu.math;
import xanadu.stage;
import xanadu.store;
import xanadu.colour;
__exported import xanadu.filter;

/// Something to read colours from: the screen so far, the item's texture or any texture.
public interface IPicture
{
    /// Its colour at `uv` (0..1 across it), straight; `lod` reads a blurrier mip (0 the sharpest).
    public float4 at(float2 uv, float lod);

    /// Its size in pixels.
    public property float2 size { get; }
}

/// What has been drawn on the target so far (sampleScreen): pictures.screen(). Its mips are
/// Gaussian-filtered by the host, so a blur reads a blurrier one rather than many pixels.
public struct ScreenPicture : IPicture
{
    public float4 at(float2 uv, float lod) => sampleScreen(uv, lod);
    public property float2 size => frame.screen;
};

/// The item's own texture (sampleItem): pictures.item().
public struct ItemPicture : IPicture
{
    public float4 at(float2 uv, float lod)
    {
        float4 texel = itemTexture.SampleLevel(uv, lod);
        if (frame.itemPremultiplied > 0.5 && texel.a > 0.0)
            texel.rgb /= texel.a;
        return texel;
    }

    public property float2 size
    {
        get
        {
            float w, h;
            itemTexture.GetDimensions(w, h);
            return float2(w, h);
        }
    }
};

/// Any texture an effect binds: pictures.of(myTexture).
public struct TexturePicture : IPicture
{
    public Sampler2D texture;

    public __init(Sampler2D texture) => this.texture = texture;

    public float4 at(float2 uv, float lod) => texture.SampleLevel(uv, lod);

    public property float2 size
    {
        get
        {
            float w, h;
            texture.GetDimensions(w, h);
            return float2(w, h);
        }
    }
};

/// A sampled image handle (`sampled(image)`) as a picture covering `pixels`: `pictures.of(sampled(scene), px.size)`.
public struct SampledPicture : IPicture
{
    public Sampled source;
    public float2 pixels;

    public __init(Sampled source, float2 pixels)
    {
        this.source = source;
        this.pixels = pixels;
    }

    public float4 at(float2 uv, float lod) => source.at(uv * pixels, pixels, lod);
    public property float2 size => pixels;
};

/// A storage image as a picture covering `pixels`, bilinearly filtered: `pictures.of(scene, px.size)`.
public struct ImagePicture : IPicture
{
    public Image<float4> source;
    public float2 pixels;

    public __init(Image<float4> source, float2 pixels)
    {
        this.source = source;
        this.pixels = pixels;
    }

    public float4 at(float2 uv, float lod) => filtered(source, uv * pixels, pixels);
    public property float2 size => pixels;
};

/// Where pictures come from.
public namespace pictures
{
    /// What has been drawn on the target so far: read it at i.screenUv.
    public ScreenPicture screen() => ScreenPicture();

    /// The item's own texture: read it at i.uv.
    public ItemPicture item() => ItemPicture();

    /// Any texture the effect binds.
    public TexturePicture of(Sampler2D texture) => TexturePicture(texture);

    /// A sampled image handle (`sampled(image)`) covering `size` pixels.
    public SampledPicture of(Sampled source, float2 size) => SampledPicture(source, size);

    /// A storage image covering `size` pixels, bilinearly filtered.
    public ImagePicture of(Image<float4> source, float2 size) => ImagePicture(source, size);
}

// ---- What every picture can do ----------------------------------------------------

public extension<P : IPicture> P
{
    /// Its colour at `uv`, the sharpest mip.
    public float4 sampled(float2 uv) => at(uv, 0.0);

    /// Blurred over about `radius` pixels: a blurrier mip, smoothed by 8 reads round a ring so
    /// the mip's blocks don't show. Cheap at any radius.
    /// @cost 9
    public float4 blurred(float2 uv, float radius)
    {
        float2 texel = 1.0 / max(size, float2(1.0));
        float lod = max(log2(max(radius, 1.0)) - 1.0, 0.0);
        float4 sum = at(uv, lod) * 2.0;
        for (int k = 0; k < 8; k++)
        {
            float a = float(k) * TAU / 8.0 + 0.3927;
            sum += at(uv + float2(cos(a), sin(a)) * radius * 0.6 * texel, lod);
        }
        return sum / 10.0;
    }

    /// Smeared along `direction` (in pixels, both ways): motion blur, `taps` reads along it.
    /// @cost 12
    public float4 smeared(float2 uv, float2 direction, int taps = 12)
    {
        float2 step = direction / max(size, float2(1.0));
        float4 sum = float4(0.0);
        int n = clamp(taps, 2, 32);
        for (int k = 0; k < n; k++)
            sum += at(uv + step * (float(k) / float(n - 1) - 0.5), 0.0);
        return sum / float(n);
    }

    /// Smeared out from `centre` (uv) by `strength` (0.1 is a tenth of the way to the centre): a
    /// zoom blur, light rushing outwards.
    /// @cost 12
    public float4 zoomBlurred(float2 uv, float2 centre, float strength, int taps = 12)
    {
        float4 sum = float4(0.0);
        int n = clamp(taps, 2, 32);
        for (int k = 0; k < n; k++)
        {
            float t = float(k) / float(n - 1);
            sum += at(lerp(uv, centre, t * strength), 0.0);
        }
        return sum / float(n);
    }

    /// Turned round `centre` (uv) and smeared over `angle` radians: a spin blur.
    /// @cost 12
    public float4 spinBlurred(float2 uv, float2 centre, float angle, int taps = 12)
    {
        float2 aspect = float2(size.x / max(size.y, 1.0), 1.0);
        float4 sum = float4(0.0);
        int n = clamp(taps, 2, 32);
        for (int k = 0; k < n; k++)
        {
            float a = angle * (float(k) / float(n - 1) - 0.5);
            sum += at(centre + rotate((uv - centre) * aspect, a) / aspect, 0.0);
        }
        return sum / float(n);
    }

    /// Edges made crisper by `amount` (0 none, 1 strong): the picture minus a blur of it (unsharp mask).
    /// @cost 5
    public float4 sharpened(float2 uv, float amount = 1.0)
    {
        float2 t = 1.0 / max(size, float2(1.0));
        float4 c = at(uv, 0.0);
        float4 around = at(uv + float2(t.x, 0), 0.0) + at(uv - float2(t.x, 0), 0.0) + at(uv + float2(0, t.y), 0.0) + at(uv - float2(0, t.y), 0.0);
        return float4(c.rgb + (c.rgb - around.rgb * 0.25) * amount * 2.0, c.a);
    }

    /// How strongly the brightness changes here, 0 flat to about 1 on a hard edge (Sobel): an outline of everything.
    /// @cost 8
    public float edges(float2 uv, float width = 1.0)
    {
        float2 t = width / max(size, float2(1.0));
        float tl = at(uv + float2(-t.x, -t.y), 0.0).luminance(), tc = at(uv + float2(0, -t.y), 0.0).luminance(), tr = at(uv + float2(t.x, -t.y), 0.0).luminance();
        float ml = at(uv + float2(-t.x, 0), 0.0).luminance(), mr = at(uv + float2(t.x, 0), 0.0).luminance();
        float bl = at(uv + float2(-t.x, t.y), 0.0).luminance(), bc = at(uv + float2(0, t.y), 0.0).luminance(), br = at(uv + float2(t.x, t.y), 0.0).luminance();
        float gx = (tr + 2.0 * mr + br) - (tl + 2.0 * ml + bl);
        float gy = (bl + 2.0 * bc + br) - (tl + 2.0 * tc + tr);
        return saturate(length(float2(gx, gy)) * 0.5);
    }

    /// Lit from the top left as if pressed into metal: grey, with edges light and dark by `strength`.
    /// @cost 2
    public float4 embossed(float2 uv, float strength = 1.0)
    {
        float2 t = 1.0 / max(size, float2(1.0));
        float d = at(uv - t, 0.0).luminance() - at(uv + t, 0.0).luminance();
        return float4(float3(0.5 + d * strength * 2.0), at(uv, 0.0).a);
    }

    /// Cut into square blocks `block` pixels across, each the colour at its middle.
    public float4 pixelated(float2 uv, float block)
    {
        float2 cells = size / max(block, 1.0);
        return at((floor(uv * cells) + 0.5) / cells, 0.0);
    }

    /// Its red, green and blue pulled apart `amount` pixels, outwards from the middle (a cheap
    /// lens's colour fringes, chromatic aberration). Stronger towards the edges.
    /// @cost 3
    public float4 aberrated(float2 uv, float amount)
    {
        float2 outward = (uv - 0.5) * 2.0;
        float2 shift = outward * amount / max(size, float2(1.0));
        float4 g = at(uv, 0.0);
        return float4(at(uv + shift, 0.0).r, g.g, at(uv - shift, 0.0).b, g.a);
    }

    /// Its red, green and blue pulled apart `offset` pixels along a direction (red one way, blue the other).
    /// @cost 3
    public float4 split(float2 uv, float2 offset)
    {
        float2 shift = offset / max(size, float2(1.0));
        float4 g = at(uv, 0.0);
        return float4(at(uv + shift, 0.0).r, g.g, at(uv - shift, 0.0).b, g.a);
    }

    /// Smoothed into flat patches of colour with crisp edges between them, as if painted
    /// (Kuwahara's filter, over `radius` pixels, read 4×4 per quarter).
    /// @cost 64
    public float4 painterly(float2 uv, float radius)
    {
        float2 t = radius / 3.0 / max(size, float2(1.0));
        float3 bestMean = float3(0.0);
        float bestSpread = 1e9;
        for (int q = 0; q < 4; q++)
        {
            float2 dir = float2(q % 2 == 0 ? -1.0 : 1.0, q < 2 ? -1.0 : 1.0);
            float3 sum = float3(0.0), sumSq = float3(0.0);
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                {
                    float3 c = at(uv + dir * float2(x, y) * t, 0.0).rgb;
                    sum += c;
                    sumSq += c * c;
                }
            float3 mean = sum / 16.0;
            float3 spread = abs(sumSq / 16.0 - mean * mean);
            float total = spread.r + spread.g + spread.b;
            if (total < bestSpread) { bestSpread = total; bestMean = mean; }
        }
        return float4(bestMean, at(uv, 0.0).a);
    }

    /// Only what's brighter than `threshold` (0..1 brightness), the rest black, blurred over
    /// `radius` pixels: add it back on (blend.add) for bloom.
    /// @cost 9
    public float4 bloomed(float2 uv, float threshold, float radius)
    {
        float4 c = blurred(uv, radius);
        float over = max(c.luminance() - threshold, 0.0) / max(1.0 - threshold, 1e-3);
        return float4(c.rgb * over, c.a);
    }
}
