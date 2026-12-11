module render.aa.aa;
use render.surfaces;
use render.aa.edges;

// Slot: the frame's edges.

[Options("none|edges")] [Default(1)] uniform uint aaTechnique;

/// The scene at `uv`, its edges smoothed by the technique.
float3 aaResolve(float2 uv)
{
    switch (aaTechnique) {
    case 1u: return aaEdges(frameScene.claim(), frameGeom.claim(), uv);
    default: return sampleSurface(frameScene.claim(), uv).rgb;
    }
}
