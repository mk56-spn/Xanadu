module engine.sources;
using engine.place as place;
using engine.sound;

// Sounds that belong to a thing: an engine, a fire, a voice. An entity with a Source sounds for as long as it lives, with its place if it has
// one, as heard from the entity with an Ear: usually the camera or the player. To stop it, delete the entity or remove the Source. Whatever
// changes in it is heard, so a motion (engine.anim) of its volume is a fade.
//
//     cmd.Spawn(Car, sources.Source(SoundEngine, volume: 0.6, far: 900), place.Position(…));
//     sources.playFrom(e.position, SoundCrash, 1, far: 1200);      // once, from a place

/// `far` is how far away it can't be heard any more, and `near` how close it is at its loudest; without a `far` it is as loud everywhere.
public component Source
{
    uint sound;
    float volume = 1;
    float pitch = 1;
    float pan;                    // on top of what its place gives
    float near;
    float far;
    float fadeIn;
    float fadeOut = 0.01;
    uint group = EffectsGroup;
    bool once;                    // plays to its end and is silent then, where others begin again
}

/// Where the sounds are heard from. With a place.Rotation its own right is on the right; without, the world's x. Only one at a time.
public tag Ear;

/// The ear before this frame's systems moved it.
public singleton Hearing { float3 position; bool any; float3 right; }

struct SourceRow { uint id; uint gen; uint sound; uint group; float volume; float pitch; float pan; float fadeIn; float fadeOut; uint once; };
outbox SourceRow soundSources[128];
outbox uint soundSourceCount[1];

void BeforeFrame() { Begin(); Hear(); HearTurned(); SoundFlat(); SoundPlaced(); }

void Begin() { soundSourceCount[0] = 0; Hearing.any = false; }
void Hear(in place.Position p, Ear) { Hearing.position = p.position; Hearing.right = float3(1, 0, 0); Hearing.any = true; }
void HearTurned(in place.Rotation r, Ear) { Hearing.right = place.turn(r.rotation, float3(1, 0, 0)); }

/// How loud a sound at `at` is where the ear is, and from which side: x and y.
public float2 heardFrom(float3 at, float near, float far)
{
    if (!Hearing.any) return float2(1, 0);
    float3 way = at - Hearing.position;
    float away = length(way);
    float left = far <= 0 ? 1 : saturate((far - away) / max(far - near, 1e-4));
    // Next to the ear a sound has no side.
    float side = dot(way, Hearing.right) / max(away, max(near, 1e-4));
    return float2(left * left, 0.8 * side);
}

/// Plays a sound once from a place.
public void playFrom(float3 at, uint sound, float volume, float pitch = 1, float near = 0, float far = 0, uint group = EffectsGroup)
{
    float2 heard = heardFrom(at, near, far);
    if (heard.x > 0) playSound(sound, volume * heard.x, pitch, heard.y, group);
}

void send(Entity e, Source s, float2 heard)
{
    // One that begins again anyway needs no row while nobody hears it; one that plays once runs on.
    if (heard.x <= 0 && !s.once) return;
    uint at;
    InterlockedAdd(soundSourceCount[0], 1, at);
    if (at >= 128) return;
    SourceRow row = { e.id, e.gen, s.sound, s.group, s.volume * heard.x, s.pitch, clamp(s.pan + heard.y, -1, 1), s.fadeIn, s.fadeOut, s.once ? 1 : 0 };
    soundSources[at] = row;
}
void SoundFlat(Entity e, in Source s, !place.Position) { send(e, s, float2(1, 0)); }
void SoundPlaced(Entity e, in Source s, in place.Position p) { send(e, s, heardFrom(p.position, s.near, s.far)); }
