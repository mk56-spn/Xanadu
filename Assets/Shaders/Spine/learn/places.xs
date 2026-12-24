module learn.places;
using engine.mesh as mesh;
using engine.view as view;
using engine.place as place;
using engine.input;

// Things carried by others. The carousel turns, and its arms, the balls on them and the moons round the balls go with it. The tail is a
// chain of 24 links, each bent a little on the one before. Space lets the balls go, and catches them again.
// The two cubes at the bottom move in 20 steps a second: the left one is Smooth, the right one isn't.

component Paint { float3 colour; }
component Orbit { float turn; float reach; }
component Link { uint n; }
component Seat { Entity arm; }
tag Carousel;
tag Slider;

prefab Camera { view.View; }
prefab Sky { FillsTarget; DrawOrder(0); }
prefab Hub : mesh.CylinderShape { Carousel; place.Rotation; Paint; DrawOrder(1); }
prefab Arm : mesh.BoxShape { place.Rotation; place.Local; Paint; DrawOrder(1); }
prefab Rider : mesh.SphereShape { place.Rotation; place.Local; Seat; Paint; DrawOrder(1); }
prefab Moon : mesh.SphereShape { place.Local; Orbit; Paint; DrawOrder(1); }
prefab TailLink : mesh.CapsuleShape { place.Rotation; place.Scale; place.Local; Link; Paint; DrawOrder(1); }
prefab Cube : mesh.BoxShape { Slider; Paint; DrawOrder(1); }
singleton Background : Sky { }
singleton Ride { Entity hub; bool loose; }

void Start() { Build(); }

void Build()
{
    cmd.Spawn(Camera);
    Entity hub = cmd.Spawn(Hub, mesh.Radius(0.35), mesh.Length(1.6), place.Position(float3(-1.6, 0, 7)), Paint(float3(0.75, 0.7, 0.62)));
    Ride.hub = hub;
    for (uint i = 0; i < 4; i++) {
        float a = float(i) * 1.5707963;
        Entity arm = cmd.SpawnChild(hub, Arm, mesh.BoxSize(float3(1.9, 0.12, 0.12)), Paint(float3(0.5, 0.55, 0.65)),
            place.Local(position: float3(cos(a), 0, sin(a)) * 0.95 + float3(0, -0.6, 0), rotation: place.turned(float3(0, -a, 0)).rotation));
        Entity rider = cmd.SpawnChild(arm, Rider, Seat(arm), mesh.Radius(0.32), Paint(float3(0.92, 0.35 + 0.15 * float(i), 0.25)),
            place.Local(position: float3(0.95, 0, 0)));
        cmd.SpawnChild(rider, Moon, mesh.Radius(0.1), Orbit(float(i), 0.55), Paint(float3(0.85, 0.88, 0.95)), place.Local(position: float3(0.55, 0, 0)));
    }
    Entity on = cmd.Spawn(TailLink, Link(0), mesh.Radius(0.16), mesh.Length(0.24), place.Position(float3(2.2, 1.6, 7)), Paint(float3(0.3, 0.75, 0.6)));
    for (uint i = 1; i < 24; i++)
        on = cmd.SpawnChild(on, TailLink, Link(i), mesh.Radius(0.16), mesh.Length(0.24), Paint(lerp(float3(0.3, 0.75, 0.6), float3(0.35, 0.45, 0.95), float(i) / 23)),
            place.Local(position: float3(0, -0.24, 0), scale: 0.965));
    cmd.Spawn(Cube, mesh.BoxSize(float3(0.4, 0.4, 0.4)), place.Position(float3(-1.6, 2.3, 7)), place.Smooth, Paint(float3(0.95, 0.8, 0.35)));
    cmd.Spawn(Cube, mesh.BoxSize(float3(0.4, 0.4, 0.4)), place.Position(float3(1.6, 2.3, 7)), Paint(float3(0.6, 0.6, 0.6)));
}

[Rate(20)]
void FixedStep() { Slide(); }

void Slide(ref place.Position p, Slider) { p.position.x += cos(GameClock.time * 2) * 0.08; }

void Frame()
{
    MoveCamera();
    TurnHub();
    TurnMoons();
    BendTail();
    if (keyPressed(KeySpace)) { LetGoOrCatch(); Swap(); }
    place.Follow();
    mesh.CutShapes();
}

void MoveCamera(ref view.View v, Camera) { v = view.viewLooking(float3(0, -1.6, 0), 0, 0.2, 1); }
void TurnHub(ref place.Rotation r, Carousel) { r = place.turned(float3(0, time * 0.7, 0)); }
void TurnMoons(ref place.Local l, in Orbit o) { l.position = float3(cos(time * 3 + o.turn), 0, sin(time * 3 + o.turn)) * o.reach; }
void BendTail(ref place.Local l, in Link k) { l.rotation = place.turned(float3(0, 0, sin(time * 1.6 - float(k.n) * 0.35) * 0.16)).rotation; }

void LetGoOrCatch(Entity e, in Seat s)
{
    if (Ride.loose) cmd.AddChild(s.arm, e);
    else cmd.RemoveChild(s.arm, e);
}
void Swap() { Ride.loose = !Ride.loose; }

[Opaque]
colour PaintLook(Entity e, in Paint p, mesh.Shape, Pixel px)
{
    float3 n = mesh.shapePoint(e, px.uv).normal;
    float light = 0.25 + 0.75 * saturate(dot(n, normalize(float3(-0.5, -0.8, -0.6))));
    return float4(p.colour * light, 1);
}

colour SkyLook(Background, Pixel px) { return float4(lerp(float3(0.10, 0.12, 0.18), float3(0.2, 0.2, 0.25), px.uv.y), 1); }
