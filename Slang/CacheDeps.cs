using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// The material inputs that a graph's <c>[Cached]</c>-filling nodes actually read (reflected uniforms, custom textures,
/// and <c>[Host]</c> lists), so changing an unrelated uniform (such as a post-process slider) doesn't invalidate caches.
/// </summary>
public sealed class CacheDeps(string[] parameters, string[] textures, bool readsHostLists)
{
    public static readonly CacheDeps Empty = new([], [], false);

    public string[] Params { get; } = parameters;

    public string[] Textures { get; } = textures;

    public bool ReadsHostLists { get; } = readsHostLists;

    public static CacheDeps Compute(CompiledBuild build, IReadOnlyList<GraphNode> nodes)
    {
        HashSet<string>? parameters = null;
        HashSet<string>? textures = null;
        bool hostLists = false;
        IReadOnlyList<BuildBuffer> buffers = build.Shape.Buffers;

        void AddShader(CompiledShader shader, int paramsSet)
        {
            if (shader.Params.Length > 0)
            {
                HashSet<int>? usedOffsets = SpirvScan.UsedParamOffsets(shader.Spirv, paramsSet, 1);
                foreach (ShaderParam param in shader.Params)
                    if (usedOffsets is null || usedOffsets.Contains(param.Offset))
                        (parameters ??= new(StringComparer.Ordinal)).Add(param.Name);
            }
            foreach (string? sampler in shader.Samplers)
                if (sampler is not null and not ("itemTexture" or "screenTexture" or "depthTexture") && !sampler.StartsWith("xanaduSampled_", StringComparison.Ordinal))
                    (textures ??= new(StringComparer.Ordinal)).Add(sampler);
            foreach (int b in shader.StackBuffers)
                if (buffers[b].Host)
                    hostLists = true;
        }

        foreach (GraphNode node in nodes)
        {
            if (!node.Fills || node.IsItemMesh)
                continue;
            CompiledPass pass = build.Passes[node.Call.Pass];
            if (pass.Drawn is { } drawn)
            {
                AddShader(drawn.Vertex, 1);
                AddShader(drawn.Fragment, 3);
            }
            else
            {
                AddShader(pass.Shader, 2);
                foreach (int b in pass.Buffers)
                    if (buffers[b].Host)
                        hostLists = true;
                if (pass.OverBuffer >= 0 && buffers[pass.OverBuffer].Host)
                    hostLists = true;
                if (pass.GroupsBuffer >= 0 && buffers[pass.GroupsBuffer].Host)
                    hostLists = true;
            }
        }

        if (parameters is null && textures is null && !hostLists)
            return Empty;
        return new CacheDeps(
            parameters is null ? [] : [.. parameters.Order(StringComparer.Ordinal)],
            textures is null ? [] : [.. textures.Order(StringComparer.Ordinal)],
            hostLists);
    }
}
