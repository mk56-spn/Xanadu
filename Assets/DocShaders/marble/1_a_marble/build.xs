import xanadu;

const float RADIUS = 30;    // the marble's size, pixels
const float TILT = 0.45;    // how far the camera looks down

// The scene: every solid, written down once a frame by record, then shot by look.
const uint PARTS = 64;
const uint OBJECTS = 33;
list scene.Part parts[PARTS];
list scene.Object objects[OBJECTS];
image float4 shown;

// Up is -y here, so the floor's top sits at y = 0 and the marble's middle at y = -RADIUS.
system record once
    writes objects, parts
{
    Scene s = Scene(parts, PARTS, objects, OBJECTS);
    // One tile, copied 20 more times each way.
    s.add(Block(float3(96, 40, 96), 4).copied(float3(100, 0, 100), float3(20, 0, 20)).moved(float3(0, 20, 0)),
        Material(colours.slateGray, 10));
    s.add(Orb(RADIUS).moved(float3(0, -RADIUS, 0)), Material(colours.dodgerBlue, 90));
    s.finish();
}

system look each pixel px in shown
    reads objects, parts
{
    Lighting light = Lighting();
    light.background = colours.midnightBlue;
    float depth = 0;
    // 800 pixels back from the middle, a 1000 pixel lens, tilted to look down.
    px.value = scene.shot(parts, objects, Camera(800, 1000).orbited(0, TILT), px.canvas, light, depth);
}

present(shown);
