using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// The mesh shader a <c>[Grid(across, down)]</c> function is drawn with. It cuts the grid into tiles (<c>engine.mesh</c>'s
/// <c>gridTile</c>), works out each point of a tile and of the ring round it once into group memory, placed by the entity's
/// <c>Transform</c> when it has one, and takes a corner's normal from the points either side.
/// </summary>
internal static class FrameGrids
{
    public const string Library = "engine.mesh";

    /// <summary>The most a tile of 8 x 8 cells has.</summary>
    private const string Corners = "81", Triangles = "128";

    /// <summary>A full tile's points with the ring around them: 11 x 11.</summary>
    private const int Ring = 121;

    private static string Named(IReadOnlyDictionary<string, PackageNameRef> names, string name) => PackageRewrite.Emitted(names, Library, name);

    public static Domain Domain(IReadOnlyDictionary<string, PackageNameRef> names, string entity, IReadOnlyList<Column> columns, IReadOnlyList<string> tags, string across, string down) =>
        new MeshletDomain("_m", Corners, Triangles, null, Entity: entity, Columns: columns, Parts: $"{Named(names, "gridTiles")}(uint2(uint({across}), uint({down})))", With: tags);

    /// <summary>The group memory a grid's points are kept in.</summary>
    public static string Memory(string grid) => $"groupshared float3 {Points(grid)}[{Ring}];";

    private static string Points(string grid) => $"_spineGridPoints_{grid}";

    /// <param name="at">The call that gives the point at a uv, in the shape's own space.</param>
    public static string Body(IReadOnlyDictionary<string, PackageNameRef> names, string grid, Func<string, string> at, string across, string down)
    {
        string N(string name) => Named(names, name);
        string points = Points(grid);
        // A corner's neighbours are clamped to the shape's edge, never past it, so a normal there is one-sided.
        return $$"""
            {{N("MeshView")}} _view = {{N("meshView")}}();
            {{N("MeshTile")}} _tile = {{N("gridTile")}}(uint2(uint({{across}}), uint({{down}})), _m.part);
            _m.setCounts(_view.found ? _tile.corners : 0u, _view.found ? _tile.triangles : 0u);
            if (!_view.found) return;
            uint _w = _tile.cells.x + 3u;
            for (uint _i = _m.thread; _i < _w * (_tile.cells.y + 3u); _i += 32u) {
                float2 _uv = {{N("gridRingUv")}}(_tile, _i, _w);
                {{points}}[_i] = {{N("meshPlaced")}}(_m.entityId, {{at("_uv")}});
            }
            GroupMemoryBarrierWithGroupSync();
            for (uint _i = _m.thread; _i < _tile.corners; _i += 32u) {
                uint _k = (_i / (_tile.cells.x + 1u) + 1u) * _w + _i % (_tile.cells.x + 1u) + 1u;
                float3 _at = {{points}}[_k];
                float3 _n = normalize(cross({{points}}[_k + _w] - {{points}}[_k - _w], {{points}}[_k + 1u] - {{points}}[_k - 1u]));
                float2 _uv = _tile.uv(_i);
                _m.setCorner(_i, _view.clip(_at), _uv, _uv, float2(1.0, 1.0), _at, _n);
            }
            for (uint _i = _m.thread; _i < _tile.triangles; _i += 32u) {
                uint3 _k = _tile.triangle(_i);
                _m.setTriangle(_i, _k.x, _k.y, _k.z);
            }
            """;
    }
}
