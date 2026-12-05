// Dual Kawase blur (Marius Bjørge, ARM, SIGGRAPH 2015): what is under the item, halved four times and
// doubled back four times, each step a handful of bilinear taps round the texel. The blur's width comes
// from the chain, not from the taps, so a wide blur costs about what a narrow one does; most of the work
// is at small sizes. Left of the split it is the chain; right of it, the screen copy's own Gaussian mips
// at about the same width, to compare.
import xanadu;

image float4 down1 scale 0.5;
image float4 down2 scale 0.25;
image float4 down3 scale 0.125;
image float4 down4 scale 0.0625;
image float4 up3 scale 0.125;
image float4 up2 scale 0.25;
image float4 up1 scale 0.5;
image float4 shown;

/// How far the taps reach, in texels of the image read: 1 is the paper's; more is wider and rougher.
uniform float offset = 1;
/// Where the comparison starts, across the item: 1 shows the chain alone.
uniform float split = 0.5;
/// The screen mip the right side reads.
uniform float mip = 4;

/// The texels an image covers on this item: the box at its scale, rounded up.
float2 extent(Canvas canvas, float scale) { return max(ceil(canvas.size * scale), 1.0); }

/// The down step's taps, in texels of the image read: the middle four times, and four diagonals a texel out.
float4 down(Sampled image, float2 at, float2 size)
{
    float h = offset;
    return (image.at(at, size) * 4
        + image.at(at + float2(-h, -h), size) + image.at(at + float2(h, -h), size)
        + image.at(at + float2(-h, h), size) + image.at(at + float2(h, h), size)) / 8;
}

/// The up step's taps: four a texel out along the axes, and four diagonals half a texel out, weighted twice.
float4 up(Sampled image, float2 at, float2 size)
{
    float h = offset * 0.5;
    return (image.at(at + float2(-2 * h, 0), size) + image.at(at + float2(2 * h, 0), size)
        + image.at(at + float2(0, -2 * h), size) + image.at(at + float2(0, 2 * h), size)
        + (image.at(at + float2(-h, -h), size) + image.at(at + float2(h, -h), size)
        + image.at(at + float2(-h, h), size) + image.at(at + float2(h, h), size)) * 2) / 12;
}

/// Where a step down reads, and a step up: its own texel's middle, in texels of the image before it.
float2 below(uint2 texel) { return (float2(texel) + 0.5) * 2; }
float2 above(uint2 texel) { return (float2(texel) + 0.5) / 2; }

/// The first step reads the screen itself, a pixel out round the texel's middle.
system first each pixel texel in down1
{
    float2 px = 1 / frame.screen;
    float h = offset;
    float2 uv = texel.screenUv;
    texel.value = (sampleScreen(uv) * 4
        + sampleScreen(uv + float2(-h, -h) * px) + sampleScreen(uv + float2(h, -h) * px)
        + sampleScreen(uv + float2(-h, h) * px) + sampleScreen(uv + float2(h, h) * px)) / 8;
}

// Each step reads the image before it through its sampler: sampled(name) hands it to the helpers.
system second each pixel texel in down2 reads down1 { texel.value = down(sampled(down1), below(texel.at), extent(texel.canvas, 0.5)); }

system third each pixel texel in down3 reads down2 { texel.value = down(sampled(down2), below(texel.at), extent(texel.canvas, 0.25)); }

system fourth each pixel texel in down4 reads down3 { texel.value = down(sampled(down3), below(texel.at), extent(texel.canvas, 0.125)); }

system rise3 each pixel texel in up3 reads down4 { texel.value = up(sampled(down4), above(texel.at), extent(texel.canvas, 0.0625)); }

system rise2 each pixel texel in up2 reads up3 { texel.value = up(sampled(up3), above(texel.at), extent(texel.canvas, 0.125)); }

system rise1 each pixel texel in up1 reads up2 { texel.value = up(sampled(up2), above(texel.at), extent(texel.canvas, 0.25)); }

/// The last step up, at full size; right of the split, the Gaussian mip instead, and a line between.
system last each pixel texel in shown reads up1
{
    float across = (texel.centred.x / texel.size.x) + 0.5;
    float4 c = across < split
        ? up(sampled(up1), above(texel.at), extent(texel.canvas, 0.5))
        : sampleScreen(texel.screenUv, mip);
    c.rgb += sdf.filled(abs(across - split) * texel.size.x - 1, 1) * 0.6;
    texel.value = float4(c.rgb, 1);
}

present(shown);
