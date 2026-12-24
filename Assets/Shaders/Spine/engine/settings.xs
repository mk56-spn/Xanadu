module engine.settings;
using engine.scene as scene;

// The player's settings: kept on the disk for the next time the game is played. A setting is a component of an entity in the scene `Kept`:
//
//     [Saved] component Volumes { float music = 1; }
//     cmd.Spawn(Volumes(0.5), scene.SceneId(settings.Kept));  settings.save();
//     void Take(settings.Loaded l) { … }      // the entities are there again: a moment after each start, before anything is loaded by the game
//
// Loading is by itself, saving when it is asked for. A game that has none kept yet gets Loaded all the same.

/// The scene of everything that is kept.
public const uint Kept = 0xFFFFFFF0;
/// The slot after the last saved game's (SpineScene.SettingsSlot).
const uint SettingsSlot = 32;

public event Loaded { uint entities; }

[Uncompared] singleton Asked { bool once; }

/// Writes what is in the scene Kept to the disk, as it is at the end of this frame.
public void save() { scene.saveGame(SettingsSlot, Kept, 0); }

void BeforeFrame()
{
    if (!Asked.once) Ask();
    Hear();
}

void Ask() { Asked.once = true; scene.loadGame(SettingsSlot, Kept); }
void Hear(scene.Loaded l) { if (scene.isSlot(l.file) && scene.slotOf(l.file) == SettingsSlot) cmd.Emit(Loaded(l.entities)); }
