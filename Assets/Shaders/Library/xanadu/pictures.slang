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
