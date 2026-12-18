namespace XSlang.Compiler;

/// <summary>
/// Lowers <c>each point v of grid (a, b) of entity e (columns)</c> (<see cref="PointGridDomain"/>, spine.md §9.3 item 3,
/// level 2) to what the back end already draws: the body becomes a function of the point's uv that returns where
/// <c>v.place(p)</c> put it, and a meshlet system over the same entities cuts the grid into tiles (engine.mesh's
/// <c>meshTile</c>), works out each point of a tile and the ring round it once into group memory, placed by the
/// entity's <c>Transform</c>, and takes a corner's normal from the points either side. The function keeps the body's
/// lines, so its problems land on them.
/// </summary>
internal static class SpineGrids
{
    /// <summary>The meshlet's sizes: a tile of up to 8 x 8 cells, as engine.mesh cuts its shapes.</summary>
    private const string Corners = "81", Triangles = "128";

    /// <summary>A full tile's points with the ring around them: 11 x 11.</summary>
    private const int Ring = 121;

    public static (SpineHelper Point, SpineGeometrySystem Draw) Lower(SystemItem sys, PointGridDomain g, string body, int bodyLine, string label,
        IReadOnlyDictionary<string, PackageNameRef>? names = null)
    {
        string N(string module, string name) => PackageRewrite.Emitted(names, module, name);
        string pointType = N("engine.mesh", "SpineGridPoint"), pointFn = N("engine.mesh", "spineGridPoint");
        string meshTile = N("engine.mesh", "MeshTile"), gridTile = N("engine.mesh", "meshGridTile");
        string ringUv = N("engine.mesh", "meshGridRingUv"), placing = N("engine.mesh", "meshPlacing");
        string tilesOf = N("engine.mesh", "meshTilesOf"), transformType = N("engine.mesh", "Transform");
        string viewType = N("engine.view", "View"), drawing = N("engine.view", "viewDrawing");
        string viewFind = N("engine.view", "view_find"), clip = N("engine.view", "viewClip");
        if (g.Columns.Any(column => column.Access != Access.In))
            throw new XsError(label, sys.Line, $"{sys.Name} places points: its columns are read, `in` only");
        List<Token> tokens = Lexer.Read(body, label);
        for (int k = 0; k + 1 < tokens.Count; k++)
            if (tokens[k].IsWord && tokens[k].Text == "return" && !(k > 0 && tokens[k - 1].Is(".")) && tokens[k + 1].Is(";"))
                throw new XsError(label, bodyLine + tokens[k].Line - 1, $"{sys.Name} places points: a point body has no bare return; v.place(p) sets the point");
        string point = Function(sys.Name);
        string parameters = string.Concat(g.Columns.Select(column => $", {column.Type} {column.Name}"));
        string inner = body.TrimStart().StartsWith('{') ? body[(body.IndexOf('{') + 1)..body.LastIndexOf('}')] : body;
        // The function's head sits on the body's first line, so every line after it is the module's own.
        string text = $"float3 {point}(float2 _uv, uint _eid{parameters}) {{ {pointType} {g.Point} = {pointFn}(_uv, _eid);"
            + inner + $"\n return {g.Point}.at; }}";

        List<Column> columns = [.. g.Columns];
        string transform = columns.FirstOrDefault(column => column.Type == transformType)?.Name ?? "_spineGridPlace";
        if (transform == "_spineGridPlace")
            columns.Add(new Column(Access.In, transformType, transform));
        string grid = $"uint2(uint({g.Across}), uint({g.Down}))";
        string args = string.Concat(g.Columns.Select(column => $", {column.Name}"));
        string at(string uv) => $"{point}({uv}, {g.Entity}.id{args})";
        string shared = $"_spineGridAt_{sys.Name}";
        // The tile's points with a ring around it, each worked out once by the group and kept placed in the world; a
        // corner's normal comes from the kept points either side (clamped to the shape's edge, never past it).
        string draw = $$"""
            {
                uint _view = {{drawing}}({{viewFind}}.found, {{viewFind}}.drawing);
                {{meshTile}} _tile = {{gridTile}}({{grid}}, _m.part);
                bool _seen = _view != 0u;
                _m.setCounts(_seen ? _tile.corners : 0u, _seen ? _tile.triangles : 0u);
                if (!_seen) return;
                {{viewType}} _v = get<{{viewType}}>(_view - 1u);
                Placement3 _place = {{placing}}({{transform}});
                uint _w = _tile.cells.x + 3u;
                for (uint _i = _m.thread; _i < _w * (_tile.cells.y + 3u); _i += 32u) {
                    float2 _uv = {{ringUv}}(_tile, _i, _w);
                    {{shared}}[_i] = _place.toWorld({{at("_uv")}});
                }
                GroupMemoryBarrierWithGroupSync();
                for (uint _i = _m.thread; _i < _tile.corners; _i += 32u) {
                    uint _k = (_i / (_tile.cells.x + 1u) + 1u) * _w + _i % (_tile.cells.x + 1u) + 1u;
                    float3 _at = {{shared}}[_k];
                    float3 _n = normalize(cross({{shared}}[_k + _w] - {{shared}}[_k - _w], {{shared}}[_k + 1u] - {{shared}}[_k - 1u]));
                    float2 _uv = _tile.uv(_i);
                    _m.setCorner(_i, {{clip}}(_v, _at), _uv, _uv, float2(1.0, 1.0), _at, _n);
                }
                for (uint _i = _m.thread; _i < _tile.triangles; _i += 32u) {
                    uint3 _k = _tile.triangle(_i);
                    _m.setTriangle(_i, _k.x, _k.y, _k.z);
                }
            }
            """;
        var domain = new MeshletDomain("_m", Corners, Triangles, null, Entity: g.Entity, Columns: columns,
            Parts: $"{tilesOf}({grid})", With: g.With);
        return (new SpineHelper(point, $"groupshared float3 {shared}[{Ring}]; " + text, bodyLine, label),
            new SpineGeometrySystem(sys.Name, sys.IsPublic, domain, sys.Launch, sys.After, sys.When, draw, [], sys.Line, label));
    }

    private static string Function(string system) => $"_spineGrid_{system}";
}
