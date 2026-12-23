namespace Xanadu.Slang.Spine;

/// <summary>
/// The backdrop pyramid frosted glass reads (Docs/xslang/spine.md §1, Wall #1): after a target's first epoch, its
/// frame resampled into mip 0 and each mip filtered down from the one above, a dispatch a level in one compute pass
/// with every level bound. Every dispatch is sized by the GPU: the draw sort writes each level's groups when the
/// epoch's prep found a backdrop reader to draw, and none when it found none, so a frame with no glass builds nothing.
/// </summary>
public static class SpineBackdropCodegen
{
    public const string FirstEntry = "_spine_backdrop_first";
    public const string DownEntry = "_spine_backdrop_down";

    /// <summary>The levels the pyramid holds, each bound as an image of its own; the args table keeps a dispatch for each.</summary>
    public const int Levels = 7;

    /// <summary>The images a compute entry of a plan writes, bound as storage textures: the backdrop's alone write any.</summary>
    public static int Images(string entry) => entry is FirstEntry or DownEntry ? Levels : 0;

    /// <summary>Mip 0's least side, so every level is at least a texel: a smaller target is resampled up to it.</summary>
    public const int Least = 1 << (Levels - 1);

    /// <summary>Threads along each side of a group.</summary>
    public const int Side = 8;

    /// <summary>
    /// The levels' args, written by the draw sort's first thread at a target's first epoch: groups covering each level
    /// when some backdrop reader is drawn (<c>cut</c> set), none otherwise.
    /// </summary>
    public static string Args(string argsIndex) => $$"""
            if (_spineFrame.epoch == 0u && _gid.x == 0u && !opaque)
            {
                uint2 size = max(uint2(_spineFrame.screenSize), uint2({{Least}}u, {{Least}}u));
                bool drawn = cut != 0xFFFFFFFFu;
                for (uint m = 0u; m < {{Levels}}u; m++)
                {
                    uint2 at = size >> m;
                    _spineArgs()[{{argsIndex}} + m] = drawn ? uint4((at.x + {{Side - 1}}u) / {{Side}}u, (at.y + {{Side - 1}}u) / {{Side}}u, 1u, 0u) : uint4(0u, 1u, 1u, 0u);
                }
            }
        """;

    /// <summary>
    /// Every level as a read-write storage image in SDL's compute set 1, and reading and writing one by its number (in
    /// the shared header: the entries' suffixes are compiled together, so each may declare only itself).
    /// </summary>
    public static string Header()
    {
        var sb = new System.Text.StringBuilder();
        for (int m = 0; m < Levels; m++)
            sb.AppendLine($"[[vk::binding({m}, 1)]] [[vk::image_format(\"rgba16f\")]] RWTexture2D<float4> _spineBackdrop{m};");
        sb.AppendLine("float4 _spineBackdropAt(uint m, uint2 p) {\n    switch (m) {");
        for (int m = 0; m < Levels; m++)
            sb.AppendLine($"    case {m}u: return _spineBackdrop{m}[p];");
        sb.AppendLine("    default: return float4(0.0, 0.0, 0.0, 0.0);\n    }\n}");
        sb.AppendLine("void _spineBackdropSet(uint m, uint2 p, float4 v) {\n    switch (m) {");
        for (int m = 0; m < Levels; m++)
            sb.AppendLine($"    case {m}u: _spineBackdrop{m}[p] = v; break;");
        sb.AppendLine("    default: break;\n    }\n}");
        return sb.ToString();
    }

    /// <summary>Mip 0: the target (its bindless index in the frame's <c>backdropBindless</c>) resampled to it.</summary>
    public static string First() => $$"""
        [shader("compute")] [numthreads({{Side}}, {{Side}}, 1)]
        void {{FirstEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            uint2 size;
            _spineBackdrop0.GetDimensions(size.x, size.y);
            if (any(_tid.xy >= size)) return;
            float2 uv = (float2(_tid.xy) + 0.5) / float2(size);
            _spineBackdrop0[_tid.xy] = xanaduBindless2D[NonUniformResourceIndex(_spineFrame.backdropBindless)].SampleLevel(xanaduBindlessSamplers[0], uv, 0.0);
        }
        """;

    /// <summary>
    /// Level <c>round</c> from the one above, filtered as a linear blit is: the bilinear blend at the source point under
    /// the texel's centre, which for an even size is the 2x2 average and for an odd one spreads the source evenly.
    /// </summary>
    public static string Down() => $$"""
        [shader("compute")] [numthreads({{Side}}, {{Side}}, 1)]
        void {{DownEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            uint m = _spineFrame.round;
            uint2 full;
            _spineBackdrop0.GetDimensions(full.x, full.y);
            uint2 from = max(full >> (m - 1u), uint2(1u, 1u)), to = max(full >> m, uint2(1u, 1u));
            if (any(_tid.xy >= to)) return;
            float2 at = max((float2(_tid.xy) + 0.5) * float2(from) / float2(to) - 0.5, 0.0);
            uint2 a = min(uint2(at), from - 1u), b = min(a + 1u, from - 1u);
            float2 f = at - float2(a);
            float4 top = lerp(_spineBackdropAt(m - 1u, a), _spineBackdropAt(m - 1u, uint2(b.x, a.y)), f.x);
            float4 bottom = lerp(_spineBackdropAt(m - 1u, uint2(a.x, b.y)), _spineBackdropAt(m - 1u, b), f.x);
            _spineBackdropSet(m, _tid.xy, lerp(top, bottom, f.y));
        }
        """;
}
