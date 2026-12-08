namespace Xanadu.Slang;

/// <summary>
/// The generated module of a mesh draw (<c>[MeshDraw]</c>): its mesh entry point, and with <c>task:</c> a task entry
/// point in the same module (the device layer gives the pipeline both stages, HostCore/Native/device_layer.c).
/// </summary>
internal static class MeshDrawWrap
{
    /// <summary>The mesh stage's entry point.</summary>
    public const string Entry = "xanaduMeshDraw";

    /// <summary>The task stage's entry point, when the draw has one.</summary>
    public const string TaskEntry = "xanaduTask";

    /// <summary>Copies a task workgroup weighs, one a thread.</summary>
    public const int TaskThreads = 32;

    /// <summary>The most mesh workgroups one task workgroup launches (its payload's room).</summary>
    private const int MostLaunches = 256;

    /// <summary>
    /// A mesh draw's module. Each mesh thread calls the draw's function once per corner and triangle it owns, the corner
    /// starting on the item's middle with its quad as <c>rest</c>; corners leave as a [Draw]'s vertex stage hands them on.
    /// With <c>counts:</c> the workgroup makes only as many as that function gives (copy set, the same for every thread).
    /// Triangles join once every corner is placed, so each can be dropped by where its corners went (<see cref="Culling"/>).
    /// A draw that <paramref name="exits"/> onto the frame takes the IDE's camera when asked (<see cref="PreviewCamera"/>).
    /// With <c>task:</c> a task workgroup weighs <see cref="TaskThreads"/> copies, each launching as many mesh workgroups
    /// as that function gives (0 drops it), and a mesh workgroup draws the copy that launched it (<c>launch</c> its number).
    /// </summary>
    public static string Wrap(string name, string source, string make, (int Corners, int Triangles, string? Counts, string? Task) mesh,
        bool orderDepth, bool oneSided, bool exits, BuildParameter[]? parameters = null, StackBuild? build = null, BuildPass? pass = null)
    {
        (int corners, int triangles, string? counts, string? task) = mesh;
        BuildParameter[] drawParams = parameters ?? [];
        bool isLib = pass?.Library is not null && build is not null;
        string bareArgs = isLib ? LibraryCallWrap.Args(build!, pass!, "xanaduDrawQuad", leadingComma: false) : DrawWrap.ScalarArgs(drawParams, "xanaduDrawQuad", leadingComma: false);
        string makeArgs = isLib ? LibraryCallWrap.Args(build!, pass!, "xanaduDrawQuad") : DrawWrap.ScalarArgs(drawParams, "xanaduDrawQuad");
        string stripped = BuildText.Blank(source);
        string countsTarget = counts is null ? "" : pass is not null ? LibraryCallWrap.Target(pass, counts) : $"effect0::{counts}";
        string countsCall = counts is null ? "" : isLib || DrawWrap.TakesArgs(stripped, counts) ? $"{countsTarget}({bareArgs})" : $"{countsTarget}()";
        string counted = counts is null ? $"uint2({corners}, {triangles})" : $"min({countsCall}, uint2({corners}, {triangles}))";
        string makeTarget = pass is not null ? LibraryCallWrap.Target(pass, make) : $"effect0::{make}";
        string z = orderDepth ? "d.depth" : "(0.5 + 0.5 * d.depth / (abs(d.depth) + 1024.0))";
        int most = Math.Max(corners, triangles), threads = Math.Min(most, 128);
        string clock = SlangShaders.TimelineClock(source, shading: false);
        (string imports, string code, string label) = SlangShaders.Split(name, source);
        string libImport = pass?.Library is { } from ? $"import {from.Module};" : "";
        string loaded = task is null ? "" : ", in payload XanaduTaskLoad xanaduLoaded";
        string picked = task is null
            // A workgroup a copy: as instances, or one after another drawn flat.
            ? "copy = xanaduDrawQuad.firstCopy + group.y + group.x;"
            : "copy = xanaduLoaded.picked[group.x] >> 8;\n    launch = xanaduLoaded.picked[group.x] & 0xFFu;";
        string taskTarget = task is null ? "" : pass is not null ? LibraryCallWrap.Target(pass, task) : $"effect0::{task}";
        string taskCall = task is null ? "" : isLib || DrawWrap.TakesArgs(stripped, task) ? $"{taskTarget}({bareArgs})" : $"{taskTarget}()";
        return $$"""
            import xanadu.stage;
            {{libImport}}
            {{imports}}
            namespace effect0 {
            #line 1 "{{label}}"
            {{code}}
            #line 1 "{{label}} (wrapper)"
            }
            #line 1 "{{label}} (wrapper)"
            {{DrawWrap.DrawQuadStruct}}
            [[vk::binding(0, 1)]] ConstantBuffer<XanaduDrawQuad> xanaduDrawQuad;
            struct XanaduDrawVaryings { ItemVaryings item; float3 world : TEXCOORD4; float3 normal : TEXCOORD5; nointerpolation uint triangle : TEXCOORD6; };
            struct XanaduMeshTriangle { uint id : SV_PrimitiveID; bool culled : SV_CullPrimitive; };
            groupshared float2 xanaduSpots[{{corners}}];
            groupshared uint3 xanaduJoined[{{triangles}}];
            groupshared bool xanaduBehind[{{corners}}];
            {{Culling(oneSided)}}
            {{Perspective}}
            {{(task is null ? "" : Task(taskCall, clock))}}
            [shader("mesh")]
            [numthreads({{threads}}, 1, 1)]
            [outputtopology("triangle")]
            void {{Entry}}(uint thread : SV_GroupThreadID, uint3 group : SV_GroupID{{loaded}},
                OutputVertices<XanaduDrawVaryings, {{corners}}> corners, OutputIndices<uint3, {{triangles}}> triangles,
                OutputPrimitives<XanaduMeshTriangle, {{triangles}}> faces)
            {
                vertexClock();
                {{PreviewCamera.Set(source, exits)}}
                boxSize = float2(length(xanaduDrawQuad.xAxis), length(xanaduDrawQuad.yAxis));
                {{picked}}
                {{clock}}
                uint2 xanaduCounts = {{counted}};
                SetMeshOutputCounts(xanaduCounts.x, xanaduCounts.y);
                XanaduDrawQuad q = xanaduDrawQuad;
                float2 middle = q.corner + 0.5 * (q.xAxis + q.yAxis);
                for (uint k = thread; k < {{most}}; k += {{threads}})
                {
                    MeshPart m;
                    m.thread = k;
                    m.corner = { middle, float2(0.5), float4(1.0), 0.5 * float2(length(q.xAxis), length(q.yAxis)),
                        canvasFrom(q.xAxis, q.yAxis, q.corner, float2(0.5)), k, 0.0, float3(0.0), float3(0.0) };
                    m.triangle = uint3(0);
                    m.nth = launch;
                    m.eyeSpace = float3(0.0);
                    m.perspective = false;
                    MeshPart made = {{makeTarget}}(m{{makeArgs}});
                    if (k < xanaduCounts.x)
                    {
                        ItemVertex d = made.corner;
                        ItemVaryings o = varyings(d);
                        o.position.z = q.slice.x + q.slice.y * {{z}};
                        if (made.perspective)
                            o.position = xanaduSeen(made.eyeSpace, middle, q.slice);
                        o.rest = d.position;
                        o.instance = copy;
                        XanaduDrawVaryings drawn = { o, d.world, d.normal, k };
                        corners[k] = drawn;
                        xanaduSpots[k] = made.perspective ? viewed(middle + made.eyeSpace.xy / max(made.eyeSpace.z, {{Near}})) : viewed(d.position);
                        xanaduBehind[k] = made.perspective && made.eyeSpace.z < {{Near}};
                    }
                    if (k < xanaduCounts.y)
                        xanaduJoined[k] = min(made.triangle, uint3(xanaduCounts.x - 1));
                }

                // Every corner placed: each triangle is dropped where it can show nothing (xanaduCulled).
                GroupMemoryBarrierWithGroupSync();
                for (uint k = thread; k < xanaduCounts.y; k += {{threads}})
                {
                    uint3 t = xanaduJoined[k];
                    triangles[k] = t;
                    bool cut = xanaduBehind[t.x] || xanaduBehind[t.y] || xanaduBehind[t.z];
                    bool gone = xanaduBehind[t.x] && xanaduBehind[t.y] && xanaduBehind[t.z];
                    XanaduMeshTriangle face = { k, gone || (!cut && xanaduCulled(xanaduSpots[t.x], xanaduSpots[t.y], xanaduSpots[t.z])) };
                    faces[k] = face;
                }
            }
            """;
    }

    /// <summary>Where a first-person view starts and ends: a corner nearer than <see cref="Near"/> is cut away by the GPU.</summary>
    private const string Near = "4.0", Far = "32768.0";

    /// <summary>
    /// A corner seen in perspective (<c>MeshPart.perspective</c>): its clip position with w its distance ahead, so the GPU
    /// clips at the near plane and blends varyings in perspective. The view's scale (<c>camera.z</c>) is linear and its
    /// offset affine, so both multiply through by w; depth runs near to far inside the draw's slice.
    /// </summary>
    private const string Perspective = $$"""
        float4 xanaduSeen(float3 e, float2 middle, float2 slice)
        {
            float2 at = viewed(middle) * e.z + e.xy * camera.z;
            float2 ndc = at / frame.screen * 2.0 - e.z;
            float depth = slice.x * e.z + slice.y * {{Far}} * (e.z - {{Near}}) / ({{Far}} - {{Near}});
            return float4(ndc.x, -ndc.y, depth, e.z);
        }
        """;

    /// <summary>
    /// The task entry point: thread t weighs copy <c>firstCopy + workgroup × 32 + t</c> (while under the draw's copies),
    /// asking the draw's <c>task:</c> function how many mesh workgroups it launches; the launches are packed into the
    /// payload, a copy and its launch number each, and dispatched together.
    /// </summary>
    private static string Task(string task, string clock) => $$"""
        struct XanaduTaskLoad { uint picked[{{MostLaunches}}]; };
        groupshared XanaduTaskLoad xanaduLoad;
        groupshared uint xanaduTaken;
        [shader("amplification")]
        [numthreads({{TaskThreads}}, 1, 1)]
        void {{TaskEntry}}(uint thread : SV_GroupThreadID, uint3 group : SV_GroupID)
        {
            vertexClock();
            uint at = (group.y + group.x) * {{TaskThreads}} + thread;
            copy = xanaduDrawQuad.firstCopy + at;
            boxSize = float2(length(xanaduDrawQuad.xAxis), length(xanaduDrawQuad.yAxis));
            {{clock}}
            if (thread == 0)
                xanaduTaken = 0;
            GroupMemoryBarrierWithGroupSync();
            uint n = at < xanaduDrawQuad.copies ? min({{task}}, {{MostLaunches}}u) : 0u;
            uint first = 0;
            if (n > 0)
                InterlockedAdd(xanaduTaken, n, first);
            for (uint k = 0; k < n && first + k < {{MostLaunches}}; k++)
                xanaduLoad.picked[first + k] = (copy << 8) | k;
            GroupMemoryBarrierWithGroupSync();
            DispatchMesh(min(xanaduTaken, {{MostLaunches}}u), 1, 1, xanaduLoad);
        }
        """;

    /// <summary>
    /// What a mesh draw drops, from its corners in target pixels: a triangle of no area, one whose box misses every
    /// eighth of a pixel along x or along y (no pixel centre and no 4× MSAA sample can fall in it: those sit on
    /// eighths), and with <c>[OneSided]</c> one facing away (wound anticlockwise on the y-down target, as the
    /// shade's <c>frontFacing</c> reads it).
    /// </summary>
    public static string BatchHeader(string name, string source, string libImports = "")
    {
        (string imports, string code, string label) = SlangShaders.Split(name, source);
        return $$"""
            import xanadu.stage;
            {{libImports}}
            {{imports}}
            namespace effect0 {
            #line 1 "{{label}}"
            {{code}}
            #line 1 "{{label}} (wrapper)"
            }
            #line 1 "{{label}} (wrapper)"
            {{DrawWrap.DrawQuadStruct}}
            [[vk::binding(0, 1)]] ConstantBuffer<XanaduDrawQuad> xanaduDrawQuad;
            struct XanaduDrawVaryings { ItemVaryings item; float3 world : TEXCOORD4; float3 normal : TEXCOORD5; nointerpolation uint triangle : TEXCOORD6; };
            struct XanaduMeshTriangle { uint id : SV_PrimitiveID; bool culled : SV_CullPrimitive; };
            {{Culling(false, "xanaduCulled0")}}
            {{Culling(true, "xanaduCulled1")}}
            {{Perspective}}
            """;
    }

    public static string MeshEntry(string entry, int id, string source, string stripped, string make, (int Corners, int Triangles, string? Counts, string? Task) mesh,
        bool orderDepth, bool oneSided, bool exits, string clock, BuildParameter[]? parameters = null, StackBuild? build = null, BuildPass? pass = null)
    {
        (int corners, int triangles, string? counts, _) = mesh;
        BuildParameter[] drawParams = parameters ?? [];
        bool isLib = pass?.Library is not null && build is not null;
        string bareArgs = isLib ? LibraryCallWrap.Args(build!, pass!, "xanaduDrawQuad", leadingComma: false) : DrawWrap.ScalarArgs(drawParams, "xanaduDrawQuad", leadingComma: false);
        string makeArgs = isLib ? LibraryCallWrap.Args(build!, pass!, "xanaduDrawQuad") : DrawWrap.ScalarArgs(drawParams, "xanaduDrawQuad");
        string countsTarget = counts is null ? "" : pass is not null ? LibraryCallWrap.Target(pass, counts) : $"effect0::{counts}";
        string countsCall = counts is null ? "" : isLib || DrawWrap.TakesArgs(stripped, counts) ? $"{countsTarget}({bareArgs})" : $"{countsTarget}()";
        string counted = counts is null ? $"uint2({corners}, {triangles})" : $"min({countsCall}, uint2({corners}, {triangles}))";
        string makeTarget = pass is not null ? LibraryCallWrap.Target(pass, make) : $"effect0::{make}";
        string z = orderDepth ? "d.depth" : "(0.5 + 0.5 * d.depth / (abs(d.depth) + 1024.0))";
        int most = Math.Max(corners, triangles), threads = Math.Min(most, 128);
        string culledFn = oneSided ? "xanaduCulled1" : "xanaduCulled0";
        return $$"""
            groupshared float2 xanaduSpots_{{id}}[{{corners}}];
            groupshared uint3 xanaduJoined_{{id}}[{{triangles}}];
            groupshared bool xanaduBehind_{{id}}[{{corners}}];
            [shader("mesh")]
            [numthreads({{threads}}, 1, 1)]
            [outputtopology("triangle")]
            void {{entry}}(uint thread : SV_GroupThreadID, uint3 group : SV_GroupID,
                OutputVertices<XanaduDrawVaryings, {{corners}}> corners, OutputIndices<uint3, {{triangles}}> triangles,
                OutputPrimitives<XanaduMeshTriangle, {{triangles}}> faces)
            {
                vertexClock();
                {{PreviewCamera.Set(source, exits)}}
                boxSize = float2(length(xanaduDrawQuad.xAxis), length(xanaduDrawQuad.yAxis));
                copy = xanaduDrawQuad.firstCopy + group.y + group.x;
                {{clock}}
                uint2 xanaduCounts = {{counted}};
                SetMeshOutputCounts(xanaduCounts.x, xanaduCounts.y);
                XanaduDrawQuad q = xanaduDrawQuad;
                float2 middle = q.corner + 0.5 * (q.xAxis + q.yAxis);
                for (uint k = thread; k < {{most}}; k += {{threads}})
                {
                    MeshPart m;
                    m.thread = k;
                    m.corner = { middle, float2(0.5), float4(1.0), 0.5 * float2(length(q.xAxis), length(q.yAxis)),
                        canvasFrom(q.xAxis, q.yAxis, q.corner, float2(0.5)), k, 0.0, float3(0.0), float3(0.0) };
                    m.triangle = uint3(0);
                    m.nth = launch;
                    m.eyeSpace = float3(0.0);
                    m.perspective = false;
                    MeshPart made = {{makeTarget}}(m{{makeArgs}});
                    if (k < xanaduCounts.x)
                    {
                        ItemVertex d = made.corner;
                        ItemVaryings o = varyings(d);
                        o.position.z = q.slice.x + q.slice.y * {{z}};
                        if (made.perspective)
                            o.position = xanaduSeen(made.eyeSpace, middle, q.slice);
                        o.rest = d.position;
                        o.instance = copy;
                        XanaduDrawVaryings drawn = { o, d.world, d.normal, k };
                        corners[k] = drawn;
                        xanaduSpots_{{id}}[k] = made.perspective ? viewed(middle + made.eyeSpace.xy / max(made.eyeSpace.z, {{Near}})) : viewed(d.position);
                        xanaduBehind_{{id}}[k] = made.perspective && made.eyeSpace.z < {{Near}};
                    }
                    if (k < xanaduCounts.y)
                        xanaduJoined_{{id}}[k] = min(made.triangle, uint3(xanaduCounts.x - 1));
                }

                GroupMemoryBarrierWithGroupSync();
                for (uint k = thread; k < xanaduCounts.y; k += {{threads}})
                {
                    uint3 t = xanaduJoined_{{id}}[k];
                    triangles[k] = t;
                    bool cut = xanaduBehind_{{id}}[t.x] || xanaduBehind_{{id}}[t.y] || xanaduBehind_{{id}}[t.z];
                    bool gone = xanaduBehind_{{id}}[t.x] && xanaduBehind_{{id}}[t.y] && xanaduBehind_{{id}}[t.z];
                    XanaduMeshTriangle face = { k, gone || (!cut && {{culledFn}}(xanaduSpots_{{id}}[t.x], xanaduSpots_{{id}}[t.y], xanaduSpots_{{id}}[t.z])) };
                    faces[k] = face;
                }
            }
            """;
    }

    private static string Culling(bool oneSided, string fnName = "xanaduCulled") => $$"""
        bool {{fnName}}(float2 a, float2 b, float2 c)
        {
            float area = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
            if (area == 0.0{{(oneSided ? " || area < 0.0" : "")}})
                return true;
            float2 low = min(a, min(b, c)) * 8.0, high = max(a, max(b, c)) * 8.0;
            return any(floor(high) < ceil(low));
        }
        """;
}
