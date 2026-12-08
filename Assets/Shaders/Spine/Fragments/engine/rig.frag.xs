module engine.rig.frag;
use engine.rig;

// Doll 3 Fragment: shades RigJoint parts with directional rim lighting.
system rig_shade
    each fragment px of entity e (in RigJoint j)
{
    float ndl = saturate(dot(normalize(px.normal), normalize(float3(0.3, 0.8, 0.5))));
    float3 baseCol = j.colour.a > 0.0 ? j.colour.rgb : float3(0.75, 0.78, 0.85);
    float3 lit = baseCol * (0.35 + 0.65 * ndl);
    merge float4(lit, j.colour.a > 0.0 ? j.colour.a : 1.0) into e.target with blend mix;
}
