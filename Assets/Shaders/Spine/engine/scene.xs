module engine.scene;

// Scenes, prefabs and saving (Docs/xslang/spine.md §9.4i, Docs/engine.md step 5). An entity belongs to a scene by
// wearing SceneId: it is indexed by the scene's id, so the plan's generated scene step (Spine/SpineScene.cs) lists a
// scene's entities in id order, saves their [Saved] components and relations by field name and type, their [Saved]
// tags, their tree links and their link targets as local ids into Assets/Scenes/<module path>.xscene, and loads or
// instances such a scene file as fresh entities. A stack's scene file is read when it starts; EDIT / PLAY / STOP take
// a snapshot of the edited scene world and put it back, and SAVE SCENE asks the outbox for its bytes, which the host
// writes.

/// The scene an entity belongs to (its scene id, 0 when none).
public indexed component SceneId {
    uint scene;
}
