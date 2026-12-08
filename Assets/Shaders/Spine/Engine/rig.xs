module engine.rig;

// Skeletal Rig Skinning & Verlet Cloth Simulation on the 3-Doll Spine:
// Doll 1 steps Verlet cloth nodes with gravity, damping, pin locking, and outbox readback;
// Doll 2 meshlet emits deformed rig part quads in screen/rig space;
// Doll 3 shades lit rig parts with subtle rim lighting.

public component RigJoint {
    float4 position; // x, y, z, scale
    float4 rotation; // cos, sin, widthPx, heightPx
    float4 colour;   // part tint rgba
}

public component ClothNode {
    float4 pos;      // xyz, mass
    float4 prevPos;  // xyz, damping
    float4 pin;      // pinX, pinY, pinZ, isPinned (>0.5)
}

public struct RigPoseIn {
    float4x4 rootTransform;
}

public struct ClothOutRow {
    float4 worldPos;
}

inbox RigPoseIn rigPoses[64];
outbox ClothOutRow clothReadback[256];

system cloth_step
    each entity e (inout ClothNode c)
{
    if (c.pin.w > 0.5)
    {
        c.pos.xyz = c.pin.xyz;
        c.prevPos.xyz = c.pin.xyz;
    }
    else
    {
        float damp = c.prevPos.w > 0.0 ? c.prevPos.w : 0.98;
        float3 vel = (c.pos.xyz - c.prevPos.xyz) * damp;
        c.prevPos.xyz = c.pos.xyz;
        c.pos.xyz += vel + float3(0.0, 980.0, 0.0) * (dt * dt);
    }

    if (e.id < 256u)
        clothReadback[e.id].worldPos = float4(c.pos.xyz, 1.0);
}

system rig_mesh
    each meshlet m (4 corners, 2 triangles) of entity e (in RigJoint j)
{
    m.setCounts(4u, 2u);
    if (_tid.x == 0u)
    {
        float2 center = j.position.xy;
        float hw = max(j.rotation.z * 0.5, 4.0) * max(j.position.w, 0.01);
        float hh = max(j.rotation.w * 0.5, 4.0) * max(j.position.w, 0.01);
        float c = j.rotation.x;
        float s = j.rotation.y;
        float2 ax = float2(c, s) * hw;
        float2 ay = float2(-s, c) * hh;
        float2 invScreen = 2.0 / max(screenSize, float2(1.0, 1.0));

        float2 p0 = center - ax - ay;
        float2 p1 = center + ax - ay;
        float2 p2 = center + ax + ay;
        float2 p3 = center - ax + ay;

        m.setCorner(0u, float4(p0.x * invScreen.x - 1.0, 1.0 - p0.y * invScreen.y, 0.0, 1.0), float2(0.0, 0.0));
        m.setCorner(1u, float4(p1.x * invScreen.x - 1.0, 1.0 - p1.y * invScreen.y, 0.0, 1.0), float2(1.0, 0.0));
        m.setCorner(2u, float4(p2.x * invScreen.x - 1.0, 1.0 - p2.y * invScreen.y, 0.0, 1.0), float2(1.0, 1.0));
        m.setCorner(3u, float4(p3.x * invScreen.x - 1.0, 1.0 - p3.y * invScreen.y, 0.0, 1.0), float2(0.0, 1.0));
        m.setTriangle(0u, 0u, 1u, 2u);
        m.setTriangle(1u, 0u, 2u, 3u);
    }
    raster m;
}

system rig_shade
    each fragment px of entity e (in RigJoint j)
{
    float ndl = saturate(dot(normalize(px.normal), normalize(float3(0.3, 0.8, 0.5))));
    float3 baseCol = j.colour.a > 0.0 ? j.colour.rgb : float3(0.75, 0.78, 0.85);
    float3 lit = baseCol * (0.35 + 0.65 * ndl);
    merge float4(lit, j.colour.a > 0.0 ? j.colour.a : 1.0) into e.target with blend mix;
}
