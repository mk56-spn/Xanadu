module engine.scene;

// Scenes, prefabs and saving (Docs/xslang/spine.md §9.4i, Docs/engine.md step 5). An entity belongs to a scene by
// wearing SceneId. The plan's generated scene step (Spine/SpineScene.cs) lists a scene's entities in id order, with
// those of other scenes nested below them, saves their [Saved] components and relations by field name and type, their [Saved]
// tags, their tree links and their link targets as local ids into [[module path]].xscene files under Assets/Scenes,
// and loads or instances such a scene file as fresh entities in parallel batches and chunks across frames.
//
// A stack names its scene files with declarations: `scene Level = "learn/scene";` — the first is the stack's own scene
// file, read when it starts and written by SAVE SCENE; any others name prefabs or scenes the game asks for. A system
// (Doll 1) asks the host to act on one with these intrinsics, writing a row to the generated ask outbox the host reads
// each frame (the host reads the file through Storage, or writes it):
//   sceneSave(file, sceneId);               // serialise sceneId to file
//   sceneLoad(file, sceneId);               // load file, its entities in sceneId (0: the file's own scene id)
//   sceneInstance(file, sceneId, parent);   // instance file's roots under parent Entity, in sceneId (0: the file's)

/// The scene an entity belongs to (its scene id, 0 when none).
public indexed component SceneId {
    uint scene;
}
