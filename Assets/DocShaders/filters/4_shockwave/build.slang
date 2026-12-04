import xanadu;

Image<float4> scene;   // drawn first, every frame
Image<float4> shown;   // what we show: the scene, read back through a filter

// The scene: a night sky, a setting sun, two hills and a sign. Any drawing would do.
colour drawScene(float2 p)
{
    colour c = colours.midnightBlue.mixed(colours.mediumPurple, saturate(0.5 + p.y / 180));
    c.paint(Circle(1.5).tiled(float2(53, 41)).moved(float2(time * 4, 0)).filled(p) * 0.7, colours.white);
    c.paint(Circle(55).moved(float2(-150, 0)).filled(p), colours.orange);
    c.paint(Circle(400).moved(float2(-200, 470)).filled(p), colours.darkSlateBlue);
    c.paint(Circle(360).moved(float2(220, 480)).filled(p), colours.indigo);
    let sign = Label(text("XANADU").sans(), 46).rotated(-0.08).moved(float2(120, -70));
    c.paint(sign.haloed(p, 8, 2), colours.hotPink.withAlpha(0.6));
    c.paint(sign.filled(p), colours.white);
    return c;
}

// The scene as a picture: anything with at(uv, lod) and a size is one, and then every
// filter in xanadu.filter can read it. Ours has no blurrier copies, so it ignores lod.
struct Drawn : IPicture
{
    float2 pixels;
    float4 at(float2 uv, float lod) => filtered(scene, uv * pixels, pixels);
    property float2 size { get { return pixels; } }
};

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    scene[group.pixel] = drawScene(canvas.centred);
}

// The scene as it is left of a sliding line, filtered right of it.
float4 compared(float4 before, float4 after, float2 uv)
{
    float line = 0.5 + 0.45 * sin(time * 0.6);
    float4 c = uv.x < line ? before : after;
    return lerp(c, float4(1), step(abs(uv.x - line), 0.0012));
}

[Pixels]
void look(ItemInput i, Canvas canvas)
{
    Drawn picture;
    picture.pixels = canvas.size;
    float2 uv = (float2(group.pixel) + 0.5) / canvas.size;

    float2 pixel = float2(group.pixel) + 0.5;

    // A ring racing out from the middle every 2 seconds, pushing pixels outwards as it passes.
    Clip wave = clock.looped(2).clip(0, 1.2).eased(eases.outQuad);
    float2 push = filter.shockwave(pixel, canvas.size / 2, 520 * wave.progress, 40, 45 * (1 - wave.progress));

    // Read the picture somewhere else: that's all a distortion is.
    float2 moved = uv + push / canvas.size;

    // Where it pushes hardest, split the colours too.
    float4 after = picture.aberrated(moved, length(push) * 0.6);
    shown[group.pixel] = compared(picture.sampled(uv), after, uv);
}

void graph()
{
    draw();
    look();
    present(shown);
}
