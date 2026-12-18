module scene_load;

// The bench's 100,000-entity load probe (Tools/Bench/Spine/scene_load.json): the bench host generates the scene file
// and streams it in through the scene inbox in chunks across frames; the scene step validates, spawns and applies it.

scene Bench = "bench/scene";
indexed component SceneId { uint scene; }
[Saved] component Small { uint v; }
