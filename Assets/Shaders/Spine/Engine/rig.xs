module engine.rig;

public component RigJoint {
    float4 position;
    float4 rotation;
    float4 scale;
}

public component ClothNode {
    float4 pos;
    float4 prevPos;
    float4 pin;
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
        return;
    float3 vel = (c.pos.xyz - c.prevPos.xyz) * 0.98;
    c.prevPos.xyz = c.pos.xyz;
    c.pos.xyz += vel + float3(0.0, -9.81, 0.0) * (dt * dt);
}

system rig_mesh
    each meshlet m (64 corners, 96 triangles) of entity e (in RigJoint j)
{
    raster m;
}

system rig_shade
    each fragment px of entity e (in RigJoint j)
{
    float ndl = saturate(dot(normalize(px.normal), normalize(float3(0.3, 0.8, 0.5))));
    float3 lit = float3(0.2, 0.22, 0.26) + float3(0.75, 0.78, 0.85) * ndl;
    merge float4(lit, 1.0) into e.target with blend mix;
}
