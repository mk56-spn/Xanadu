module misc.mannequin.data;

// Custom GPU mesh + rig format for the PS1 fighter mannequin, stored in Assets/ShaderData/misc/mannequin_*.xsd
// via XSlang's native pool Buffer save/load mechanism.

public const uint MaxMannequinVerts = 4096u;
public const uint MaxMannequinMeshlets = 128u;
public const uint MaxMannequinVidx = 6144u;
public const uint MaxMannequinTris = 8192u;
public const uint MaxMannequinBones = 32u;

// Material IDs encoded in RigVert.posMat.w
public const float MatSkin = 0.0;
public const float MatFace = 1.0;
public const float MatDress = 2.0;
public const float MatHair = 3.0;
public const float MatShoe = 4.0;

/// Rest-pose vertex with 4-bone GPU skinning weights (80 bytes).
public struct RigVert {
    float4 posMat;      // xyz = rest position (m, y down), w = material id
    float4 normShade;   // xyz = rest normal, w = baked AO / shading weight
    float4 uvParam;     // xy = uv (face uv / dress uv), zw = (grad/front flag, pleat/highlight hint)
    uint4  bones;       // bone indices b0..b3
    float4 weights;     // skin weights w0..w3 (sum = 1)
};

/// One GPU meshlet slice (<= 64 corners, <= 92 triangles).
public struct MeshletDesc {
    uint vertOffset;
    uint vertCount;
    uint triOffset;
    uint triCount;
};

/// One rest-pose bone (parent < index, -1 for root).
public struct RigBoneRest {
    float3 head;
    int    parent;
    float3 tail;
    uint   flags;
};

/// World-space 3x4 affine skinning matrix (row-major: row0, row1, row2).
public struct BoneMat {
    float4 r0;
    float4 r1;
    float4 r2;
};

/// Skinned world-space vertex ready for meshlet assembly.
public struct SkinnedVert {
    float4 posMat;
    float4 normShade;
    float4 uvParam;
};

// Shader data pools backed by Assets/ShaderData/misc/mannequin_*.xsd
pool Buffer mannequinMeta[1]     { type: uint4,       rows: 1,    file: "misc/mannequin_meta" };
pool Buffer mannequinVerts[1]    { type: RigVert,     rows: 4096, file: "misc/mannequin_verts" };
pool Buffer mannequinMeshlets[1] { type: MeshletDesc, rows: 128,  file: "misc/mannequin_meshlets" };
pool Buffer mannequinVidx[1]     { type: uint,        rows: 6144, file: "misc/mannequin_vidx" };
pool Buffer mannequinTris[1]     { type: uint,        rows: 8192, file: "misc/mannequin_tris" };
pool Buffer mannequinBones[1]    { type: RigBoneRest, rows: 32,   file: "misc/mannequin_bones" };
