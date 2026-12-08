module engine.rig.frag;
use engine.rig;

float rigLoopBlinn(float2 uv, float signDir) {
    float f = uv.x * uv.x - uv.y;
    float g = length(float2(ddx(f), ddy(f)));
    return saturate(0.5 - (f * signDir) / max(g, 1e-6));
}

bool rigInsideMask(RigSpan s, float2 p) {
    for (uint t = 0u; t < s.maskTriangles; t++) {
        uint at = s.maskCorner + t * 3u;
        RigCorner a = rigCorners[at];
        RigCorner b = rigCorners[at + 1u];
        RigCorner c = rigCorners[at + 2u];
        float2 e1 = b.point - a.point;
        float2 e2 = c.point - a.point;
        float2 d = p - a.point;
        float det = rigCross2(e1, e2);
        if (abs(det) < 1e-12) continue;
        float wb = rigCross2(d, e2) / det;
        float wc = rigCross2(e1, d) / det;
        if (wb < 0.0 || wc < 0.0 || wb + wc > 1.0) continue;
        if (a.curve == 0u) return true;
        float2 uv = float2(0.5 * wb + wc, wc);
        float f = uv.x * uv.x - uv.y;
        if (a.curve == 2u ? (f >= 0.0) : (f <= 0.0)) return true;
    }
    return false;
}

[OrderDepth]
system rig_look
    each fragment px of entity e (in RigLook look, in DynamicMesh mesh)
{
    // Hardware derivatives in uniform control flow before any branch
    float cover = rigLoopBlinn(px.local, px.uv.x);

    RigDrawTri tri = mesh.at<RigDrawTri>(px.primId);
    RigSpan s = rigSpans[tri.spanIndex];
    if (s.maskTriangles > 0u && !rigInsideMask(s, px.worldPos.xy))
        discard;

    merge float4(px.normal, px.uv.y * cover) into e.target with blend mix;
}
