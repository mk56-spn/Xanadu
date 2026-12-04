import xanadu;

static const float RADIUS = 30;    // the marble's size, pixels
static const float TILT = 0.45;    // how far the camera looks down

// The scene: every solid, written down once a frame by record, then shot by look.
static const uint PARTS = 64;
static const uint OBJECTS = 33;
[Size(PARTS)] List<scene.Part> parts;
[Size(OBJECTS)] List<scene.Object> objects;
Image<float4> shown;

// Up is -y here, so the floor's top sits at y = 0 and the marble's middle at y = -RADIUS.
[Pass(1, over: 1)]
void record(uint i)
{
    Scene s = Scene(parts, PARTS, objects, OBJECTS);
    // One tile, copied 20 more times each way.
    s.add(Block(float3(96, 40, 96), 4).copied(float3(100, 0, 100), float3(20, 0, 20)).moved(float3(0, 20, 0)),
        Material(colours.slateGray, 10));
    s.add(Orb(RADIUS).moved(float3(0, -RADIUS, 0)), Material(colours.dodgerBlue, 90));
    s.finish();
}

[Pixels]
void look(ItemInput i, Canvas canvas)
{
    Lighting light = Lighting();
    light.background = colours.midnightBlue;
    float depth = 0;
    // 800 pixels back from the middle, a 1000 pixel lens, tilted to look down.
    shown[group.pixel] = scene.shot(parts, objects, Camera(800, 1000).orbited(0, TILT), canvas, light, depth);
}

void graph()
{
    record();
    look();
    present(shown);
}
