using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Rewrites <c>OpDecorate</c> <c>DescriptorSet</c> and <c>Binding</c> words in compiled SPIR-V, so every stage
/// compiles against one canonical precompiled library and places its globals, stage textures, images and samplers
/// without recompiling.
/// </summary>
internal static class SpirvBindings
{
    private const int OpFunction = 54, OpVariable = 59, OpDecorate = 71, DecorationBinding = 33, DecorationDescriptorSet = 34;
    private const uint StorageUniformConstant = 0, StorageUniform = 2;

    /// <summary>Canonical binding base in set 0 for library <c>[Global]</c> buffers before per-stage remapping.</summary>
    public const int GlobalBase = 200;

    /// <summary>Rewrites every variable whose <c>(set, binding)</c> is in <paramref name="map"/> to its target pair.</summary>
    public static byte[] Remap(byte[] code, IReadOnlyDictionary<(int Set, int Binding), (int Set, int Binding)> map,
        IReadOnlyDictionary<(int Set, int Binding), uint>? requiredStorage = null)
    {
        if (map.Count == 0 || code.Length < 20)
            return code;

        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(code);
        var setAt = new Dictionary<uint, int>();
        var bindingAt = new Dictionary<uint, int>();
        Dictionary<uint, uint>? storage = requiredStorage is not null ? [] : null;
        for (int i = 5; i < words.Length;)
        {
            int count = (int)(words[i] >> 16), opcode = (int)(words[i] & 0xFFFF);
            if (count == 0 || opcode == OpFunction)
                break;
            if (opcode == OpDecorate && count >= 4)
            {
                if (words[i + 2] == DecorationDescriptorSet)
                    setAt[words[i + 1]] = i + 3;
                else if (words[i + 2] == DecorationBinding)
                    bindingAt[words[i + 1]] = i + 3;
            }
            else if (storage is not null && opcode == OpVariable && count >= 4)
                storage[words[i + 2]] = words[i + 3];
            i += count;
        }

        byte[]? output = null;
        Span<uint> outWords = default;
        foreach ((uint id, int bWord) in bindingAt)
        {
            if (!setAt.TryGetValue(id, out int sWord))
                continue;
            var key = ((int)words[sWord], (int)words[bWord]);
            if (map.TryGetValue(key, out (int Set, int Binding) target))
            {
                if (requiredStorage is not null && requiredStorage.TryGetValue(key, out uint want)
                    && (!storage!.TryGetValue(id, out uint actual) || actual != want))
                    continue;
                if (output is null)
                {
                    output = (byte[])code.Clone();
                    outWords = MemoryMarshal.Cast<byte, uint>(output.AsSpan());
                }
                outWords[sWord] = (uint)target.Set;
                outWords[bWord] = (uint)target.Binding;
            }
        }

        return output ?? code;
    }

    /// <summary>Adds remappings for all library globals from <c>(0, GlobalBase + i)</c> to <c>(set, first + i)</c>.</summary>
    public static void AddGlobals(Dictionary<(int Set, int Binding), (int Set, int Binding)> map, int count, int set, int first)
    {
        for (int i = 0; i < count; i++)
            map[(0, GlobalBase + i)] = (set, first + i);
    }

    /// <summary>Returns a copy of <paramref name="shader"/> with remapped SPIR-V and updated sampler/uniform counts.</summary>
    public static CompiledShader With(CompiledShader shader, byte[] spirv, string[]? samplers = null, uint minUniformBuffers = 0) =>
        new(spirv, samplers ?? shader.Samplers, Math.Max(shader.UniformBuffers, minUniformBuffers), shader.Params, shader.ParamsSize, shader.StorageBuffers)
        {
            Reached = shader.Reached,
            ReadsDepth = shader.ReadsDepth,
            StackBuffers = shader.StackBuffers,
            BufferBytes = shader.BufferBytes,
            BufferLayouts = shader.BufferLayouts,
        };

    /// <summary>Remaps a fragment stage's library globals to <c>(2, first + i)</c>.</summary>
    public static CompiledShader FragmentGlobals(CompiledShader shader, int globalCount, int first)
    {
        var map = new Dictionary<(int, int), (int, int)>();
        AddGlobals(map, globalCount, 2, first);
        return With(shader, Remap(shader.Spirv, map));
    }

    /// <summary>Remaps a vertex stage: <c>frame</c> to <c>(1, 2)</c>, globals to <c>(0, 1+i)</c>, and optionally <c>depthTexture</c> to <c>(0, 0)</c>.</summary>
    public static CompiledShader VertexStage(CompiledShader shader, int globalCount, bool allowDepth)
    {
        var map = new Dictionary<(int, int), (int, int)> { [(3, 0)] = (1, SlangShaders.VertexFrameSlot) };
        if (allowDepth)
            map[(2, 2)] = (0, 0);
        AddGlobals(map, globalCount, 0, 1);
        return With(shader, Remap(shader.Spirv, map), samplers: ["depthTexture"], minUniformBuffers: SlangShaders.VertexFrameSlot + 1);
    }

    /// <summary>Remaps a compute <c>[Pass]</c> or <c>[Pixels]</c> stage: images, sampled images, stage textures/frame, and globals.</summary>
    public static CompiledShader ComputeStage(CompiledShader shader, StackBuild build, int globalCount, int[] usedImages, int[] sampled, int samplerBase)
    {
        var map = new Dictionary<(int, int), (int, int)>();
        for (int at = 0; at < usedImages.Length; at++)
            map[(1, usedImages[at])] = (1, at);
        if (samplerBase >= 0)
        {
            // xanaduTraceQuad is Uniform (2, 2); depthTexture/screenTexture are UniformConstant, frame is Uniform.
            map[(2, 2)] = (0, 0);
            map[(2, 1)] = (0, 1);
            map[(3, 0)] = (2, 0);
            var req = new Dictionary<(int, int), uint>
            {
                [(2, 2)] = StorageUniformConstant,
                [(2, 1)] = StorageUniformConstant,
                [(3, 0)] = StorageUniform,
            };
            for (int at = 0; at < sampled.Length; at++)
                map[(0, StackBuild.UnplacedSampler + sampled[at])] = (0, samplerBase + at);
            AddGlobals(map, globalCount, 0, samplerBase + sampled.Length);
            string[] names = ["depthTexture", "screenTexture", .. System.Linq.Enumerable.Select(sampled, k => $"xanaduSampled_{build.Images[k].Name}")];
            return With(shader, Remap(shader.Spirv, map, req), samplers: names, minUniformBuffers: 3);
        }
        AddGlobals(map, globalCount, 0, 0);
        return With(shader, Remap(shader.Spirv, map), samplers: []);
    }

    /// <summary>Remaps a <c>[Draw]</c> fragment stage: read images, sampled images, and globals in set 2.</summary>
    public static CompiledShader DrawFragmentStage(CompiledShader shader, StackBuild build, int globalCount, int samplerBase, int[] reads, int[] sampled)
    {
        int storageBase = samplerBase + sampled.Length;
        var map = new Dictionary<(int, int), (int, int)>();
        for (int at = 0; at < reads.Length; at++)
            map[(1, StackBuild.UnplacedImage + reads[at])] = (2, storageBase + at);
        for (int at = 0; at < sampled.Length; at++)
            map[(2, StackBuild.UnplacedSampler + sampled[at])] = (2, samplerBase + at);
        AddGlobals(map, globalCount, 2, storageBase + reads.Length);
        string[] names = sampled.Length == 0 ? shader.Samplers
            : [.. shader.Samplers, .. System.Linq.Enumerable.Select(sampled, k => $"xanaduSampled_{build.Images[k].Name}")];
        return With(shader, Remap(shader.Spirv, map), samplers: names);
    }
}
