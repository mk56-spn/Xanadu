module ui.ui3d;
use ui.ui2d;

public component Spatial3D {
    float3 position;
    float3 scale;
    float4 rotation;
    float4x4 worldMatrix;
}

public component Panel3D {
    Entity surface;
    float2 size;
    float depthOffset;
}

pool Surface ui3dPanels[8] { format: rgba16f, size: (1024, 512), depthStencil: true, life: multi_frame };

system ui3d_transform
    each entity e (inout Spatial3D s)
{
    s.worldMatrix = float4x4(
        s.scale.x, 0.0, 0.0, s.position.x,
        0.0, s.scale.y, 0.0, s.position.y,
        0.0, 0.0, s.scale.z, s.position.z,
        0.0, 0.0, 0.0, 1.0
    );
}

system ui3d_panel_mesh
    each meshlet m (4 corners, 2 triangles) of entity e (in Panel3D p)
{
    raster m;
}
