module engine.scene;

// Scene files: many entities loaded, saved and unloaded together while the game runs, and the player's saved games.
//
//   scene Cave = "levels/cave";                       // Assets/Scenes/levels/cave.xscene
//   void Start() { scene.load(Cave, 7); }             // its entities are scene 7 from now on
//   void Opened(scene.Loaded l) { … }                 // once all of them are there
//   void Leave() { scene.unload(7); }
//
// Everything asked for is done in the order it was asked, a few frames later and never in one long frame. What a file keeps is each entity
// with a SceneId: its [Saved] components, tags and relations, and its place in the tree.

/// Which scene an entity is in. Those without one are in none: no save keeps them and no unload deletes them.
public indexed component SceneId { uint scene; }

public enum Problem { None, Missing, Broken, Disk, TooBig, WorldFull, ParentGone, Unknown };

/// A scene, saved game or part of a scene is there, all of it. `version` is what the game gave the file when it saved it.
public event Loaded { uint file; uint scene; uint entities; uint version; }
/// The file is on the disk.
public event Saved { uint file; uint scene; }
/// The scene's entities are being deleted: gone in the next frame.
public event Unloaded { uint scene; }
/// Something asked for couldn't be done, and nothing in the world was changed by it. The log says more.
public event Failed { uint file; uint scene; Problem problem; }

/// How much is still to be done, for a loading bar.
[Uncompared] public singleton Loading {
    /// What is asked for and not over; 0 when all is done. It goes up a few frames after the ask.
    uint asks;
    /// How far the running load is, 0 to 1.
    float progress;
}

/// What a slot for a saved game holds. A Broken one has a file that can't be read.
public enum SlotState { Empty, Filled, Broken };
public struct Slot { SlotState state; uint version; uint minutesOld; uint unused; };
/// The game's slots, for its menu. They are read when the game starts and after each save.
[Uncompared] public singleton Slots { Slot all[32]; bool known; }

/// As the host sends them (SceneAnswers.cs).
struct SceneAnswer { uint op; uint file; uint scene; uint entities; uint version; uint problem; };
inbox SceneAnswer sceneAnswers[32];
inbox uint sceneProgress[3];
inbox Slot sceneSlots[32];

[Uncompared] singleton Unloading { uint scenes[32]; uint count; }

const uint OpSave = 1, OpLoad = 2, OpInstance = 3, OpUnload = 7, OpDeleteSlot = 8;
const uint SlotBit = 0x80000000;

/// Loads a scene file beside what is there. Its entities are scene `id` from then on.
public void load(uint file, uint id) { sceneAsk(OpLoad, file, id, 0); }
/// The same, with its topmost entities as children of `parent`: a part used many times, each time with an id of its own or its parent's.
public void loadUnder(uint file, uint id, Entity parent) { sceneAsk(OpInstance, file, id, parent.id); }
/// Deletes every entity of scene `id`, after all that was asked for before this.
public void unload(uint id) { sceneAsk(OpUnload, 0, id, 0); }
/// Writes scene `id` to a scene file as it is in this frame.
public void save(uint file, uint id) { sceneAsk(OpSave, file, id, 0); }

/// Writes scene `id` to a slot, 0 to 31. `version` comes back in Loaded: count it up when old saves need something done to them.
public void saveGame(uint slot, uint id, uint version) { sceneAsk(OpSave, slot | SlotBit, id, version); }
/// Loads a slot as scene `id`, beside what is there: unload(id) first when the game goes back to a save.
public void loadGame(uint slot, uint id) { sceneAsk(OpLoad, slot | SlotBit, id, 0); }
public void deleteGame(uint slot) { sceneAsk(OpDeleteSlot, slot | SlotBit, 0, 0); }
/// Whether an event's `file` is a saved game's slot, and which.
public bool isSlot(uint file) { return (file & SlotBit) != 0; }
public uint slotOf(uint file) { return file & ~SlotBit; }

void BeforeFrame()
{
    if (sceneAnswers.count > 0) Hear();
    if (sceneProgress.count > 0 || sceneSlots.count > 0) Note();
    if (Unloading.count > 0) { DeleteScenes(); Forget(); }
}

void Hear()
{
    uint gone = 0;
    for (uint i = 0; i < min(sceneAnswers.count, 32); i++) {
        SceneAnswer a = sceneAnswers[i];
        if (a.problem != 0) cmd.Emit(Failed(a.file, a.scene, Problem(a.problem)));
        else if (a.op == OpLoad || a.op == OpInstance) cmd.Emit(Loaded(a.file, a.scene, a.entities, a.version));
        else if (a.op == OpSave) cmd.Emit(Saved(a.file, a.scene));
        else if (a.op == OpUnload) { cmd.Emit(Unloaded(a.scene)); Unloading.scenes[gone++] = a.scene; }
    }
    Unloading.count = gone;
}

void Note()
{
    if (sceneProgress.count >= 3) {
        Loading.asks = sceneProgress[0];
        Loading.progress = sceneProgress[2] == 0 ? 0 : float(sceneProgress[1]) / float(sceneProgress[2]);
    }
    for (uint i = 0; i < min(sceneSlots.count, 32); i++) Slots.all[i] = sceneSlots[i];
    if (sceneSlots.count > 0) Slots.known = true;
}

void DeleteScenes(Entity e, in SceneId s)
{
    for (uint i = 0; i < Unloading.count; i++)
        if (Unloading.scenes[i] == s.scene) { cmd.Delete(e); return; }
}

void Forget() { Unloading.count = 0; }
