namespace XSlang.Compiler;

/// <summary>
/// Lowers <c>each point v of grid (a, b) of entity e (columns)</c> (<see cref="PointGridDomain"/>, spine.md §9.3 item 3,
/// level 2) to what the back end already draws: the body becomes a function of the point's uv that returns where
/// <c>v.place(p)</c> put it, and a meshlet system over the same entities cuts the grid into tiles (engine.mesh's
/// <c>meshTile</c>), places each corner by the entity's <c>Transform</c> and takes its normal from the points a step
/// either side. The function keeps the body's lines, so its problems land on them.
/// </summary>
internal static class SpineGrids
{
    /// <summary>The meshlet's sizes: a tile of up to 8 x 8 cells, as engine.mesh cuts its shapes.</summary>
    private const string Corners = "81", Triangles = "128";

    public static (SpineHelper Point, SpineGeometrySystem Draw) Lower(SystemItem sys, PointGridDomain g, string body, int bodyLine, string label)
    {
        if (g.Columns.Any(column => column.Access != Access.In))
            throw new XsError(label, sys.Line, $"{sys.Name} places points: its columns are read, `in` only");
        string point = Function(sys.Name);
        string parameters = string.Concat(g.Columns.Select(column => $", {column.Type} {column.Name}"));
        string inner = body.TrimStart().StartsWith('{') ? body[(body.IndexOf('{') + 1)..body.LastIndexOf('}')] : body;
        // The function's head sits on the body's first line, so every line after it is the module's own.
        string text = $"float3 {point}(float2 _uv, uint _eid{parameters}) {{ SpineGridPoint {g.Point} = spineGridPoint(_uv, _eid);"
            + inner + $"\n return {g.Point}.at; }}";

        List<Column> columns = [.. g.Columns];
        string transform = columns.FirstOrDefault(column => column.Type == "Transform")?.Name ?? "_spineGridPlace";
        if (transform == "_spineGridPlace")
            columns.Add(new Column(Access.In, "Transform", transform));
        string grid = $"uint2(uint({g.Across}), uint({g.Down}))";
        string args = string.Concat(g.Columns.Select(column => $", {column.Name}"));
        string at(string uv) => $"{point}({uv}, {g.Entity}.id{args})";
        string draw = $$"""
            {
                uint _view = viewDrawing(view_find.found, view_find.drawing);
                MeshTile _tile = meshGridTile({{grid}}, _m.part);
                bool _seen = _view != 0u;
                _m.setCounts(_seen ? _tile.corners : 0u, _seen ? _tile.triangles : 0u);
                if (!_seen) return;
                View _v = get<View>(_view - 1u);
                Placement3 _place = meshPlacing({{transform}});
                const float _h = 0.001;
                for (uint _i = _m.thread; _i < _tile.corners; _i += 32u) {
                    float2 _uv = _tile.uv(_i);
                    MeshPoint _p = meshGridPoint(_place, {{at("_uv")}},
                        {{at("_uv + float2(_h, 0.0)")}}, {{at("_uv - float2(_h, 0.0)")}},
                        {{at("_uv + float2(0.0, _h)")}}, {{at("_uv - float2(0.0, _h)")}});
                    _m.setCorner(_i, viewClip(_v, _p.at), _uv, _uv, float2(1.0, 1.0), _p.at, _p.normal);
                }
                for (uint _i = _m.thread; _i < _tile.triangles; _i += 32u) {
                    uint3 _k = _tile.triangle(_i);
                    _m.setTriangle(_i, _k.x, _k.y, _k.z);
                }
            }
            """;
        var domain = new MeshletDomain("_m", Corners, Triangles, null, Entity: g.Entity, Columns: columns,
            Parts: $"meshTilesOf({grid})", With: g.With);
        return (new SpineHelper(point, text, bodyLine, label),
            new SpineGeometrySystem(sys.Name, sys.IsPublic, domain, sys.Launch, sys.After, sys.When, draw, [], sys.Line, label));
    }

    private static string Function(string system) => $"_spineGrid_{system}";
}
