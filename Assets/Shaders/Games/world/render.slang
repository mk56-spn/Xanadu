// The G-buffer every surface draws into once (albedo, normal, world point), lit afterwards a tile at a time by the
// lamps near it (lights.slang) and by the sun or moon and the sky in `compose` (frame.slang).
//
// Moving onto the visibility buffer (xanadu.vis, Docs/gpu-ecs-plan.md §7.15): the kinds already on it are entities,
// drawn after every other surface into `visDepth` and `visIds` (sharing gDepth, so an id lands only where its kind is
// nearest), and their materials write the G-buffer at their own tiles' pixels.

/// 0 = lit, 1 = albedo, 2 = normals, 3 = light alone, 4 = lamps per tile, 5 = AO, 6 = sun shadow.
[Default(0)] uniform int gbuffer;

struct GBuffer
{
    float4 albedo;          // rgb, a = shininess (over Water it is water)
    float4 normal;          // xyz, w = how much it glows
    float4 world;           // xyz, w = 1 where something was drawn, 2 where it is under a roof
};

static const float Water = 900;

Image<float4> gAlbedo;
Image<float4> gNormal;
[Precise] Image<float4> gWorld;
[DepthStencil] Image<float> gDepth;

export struct Geometries : IGeometries = vis.Kinds<Lump, Dome, BridgeArch, SailWing, Banner, BirdFlock, Spire, PicketFence, GableRoof, BulbSphere, BoxSolid, CreatureBody, ShotBolt, TreeMesh, GrassClump, TerrainMesh>;
export struct Materials : IMaterials = vis.Tags<Rocky, Straw, BridgeStone, SailCloth, FlagCloth, Feather, SlateSpire, TimberFence, RoofTile, LampGlow, Masonry, CreatureMat, ShotGlow, TreeFoliage, GrassMat, SoilMat>;

static const uint MostClusters = 65536;
[Size(MostClusters)] Clusters clusters;
[Size(16384)] Drawn<Lump> boulders;
[Size(Stacks)] Drawn<Dome> stacks;
[Size(ArchCount)] Drawn<BridgeArch> bridgeArches;
[Size(8)] Drawn<SailWing> windmillSails;
[Size(12)] Drawn<Banner> banners;
[Size(Flocks)] Drawn<BirdFlock> flocks;
[Size(2)] Drawn<Spire> spires;
[Size(FenceChunks * 2)] Drawn<PicketFence> yardFences;
[Size(MostHouses)] Drawn<GableRoof> houseRoofs;
[Size(Lamps * Each)] Drawn<BulbSphere> lampBulbs;
[Size(MostSolids)] Drawn<BoxSolid> builtSolids;
[Size(MostCreatureParts)] Drawn<CreatureBody> mobParts;
[Size(Shots)] Drawn<ShotBolt> shotBolts;
[Size(MostClusters)] Drawn<TreeMesh> forestTrees;
[Size(GrassPatches * 16)] Drawn<GrassClump> grassClumps;
[Size(TerrainPatches * 2)] Drawn<TerrainMesh> terrainPatches;
[Size(32400)] TileLists tiles;                     // each material's 8 x 8 tiles of a 1920 x 1080 box
[Size(16)] Commands work;                          // a material pass a command

[Clear(1e30)] Image<float> visDepth;
Image<uint> visIds;

Visibility seen() => Visibility(visDepth, visIds);

/// Which tiles each material shows in.
[Pixels]
void classified(ItemInput i, Canvas canvas) { tiles.classify(seen(), clusters); }
