namespace Xanadu.Slang.Spine;

/// <summary>
/// The backdrop pyramid frosted glass reads (Docs/xslang/spine.md §1, Wall #1): after a target's first epoch, its
/// frame copied into mip 0 and each mip a 2x2 average of the one above, a dispatch a level. Every dispatch is sized by
/// the GPU: the draw sort writes each level's groups when the epoch's prep found a backdrop reader to draw, and none
/// when it found none, so a frame with no glass on it builds nothing.
/// </summary>
public static class SpineBackdropCodegen
{
    public const string FirstEntry = "_spine_backdrop_first";
    public const string DownEntry = "_spine_backdrop_down";

    /// <summary>Most levels the pyramid holds; the args table keeps a dispatch for each.</summary>
    public const int Levels = 7;

    /// <summary>Threads along each side of a group.</summary>
    public const int Side = 8;

    /// <summary>
    /// The levels' args, written by the draw sort's first thread at a target's first epoch: groups covering each level
    /// when some backdrop reader is drawn (<c>cut</c> set), none otherwise.
    /// </summary>
    public static string Args(int argsIndex) => $$"""
            if (_spineFrame.epoch == 0u && _gid.x == 0u && !opaque)
            {
                uint2 size = uint2(_spineFrame.screenSize);
                bool drawn = cut != 0xFFFFFFFFu;
                for (uint m = 0u; m < {{Levels}}u; m++)
                {
                    uint2 at = max(size >> m, uint2(1u, 1u));
                    _spineArgs()[{{argsIndex}}u + m] = drawn ? uint4((at.x + {{Side - 1}}u) / {{Side}}u, (at.y + {{Side - 1}}u) / {{Side}}u, 1u, 0u) : uint4(0u, 1u, 1u, 0u);
                }
            }
        """;

    /// <summary>
    /// The two read-write storage images the levels use, in SDL's compute set 1 (in the shared header: the entries'
    /// suffixes are compiled together, so each may declare only itself): mip 0 is written through the first; each level
    /// after reads the one above through the first and writes through the second.
    /// </summary>
    public static string Header() => """
        [[vk::binding(0, 1)]] [[vk::image_format("rgba16f")]] RWTexture2D<float4> _spineBackdropA;
        [[vk::binding(1, 1)]] [[vk::image_format("rgba16f")]] RWTexture2D<float4> _spineBackdropB;
        """;

    /// <summary>Mip 0 from the target, its bindless index in the frame's <c>backdropBindless</c>.</summary>
    public static string First() => $$"""
        [shader("compute")] [numthreads({{Side}}, {{Side}}, 1)]
        void {{FirstEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            uint2 size = uint2(_spineFrame.screenSize);
            if (any(_tid.xy >= size)) return;
            _spineBackdropA[_tid.xy] = xanaduBindless2D[NonUniformResourceIndex(_spineFrame.backdropBindless)].Load(int3(_tid.xy, 0));
        }
        """;

    /// <summary>
    /// A level from the one above, filtered as a linear blit is: the bilinear blend at the source point under the
    /// texel's centre, which for an even size is the 2x2 average and for an odd one spreads the source evenly.
    /// </summary>
    public static string Down() => $$"""
        [shader("compute")] [numthreads({{Side}}, {{Side}}, 1)]
        void {{DownEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            uint2 from, to;
            _spineBackdropA.GetDimensions(from.x, from.y);
            _spineBackdropB.GetDimensions(to.x, to.y);
            if (any(_tid.xy >= to)) return;
            float2 at = max((float2(_tid.xy) + 0.5) * float2(from) / float2(to) - 0.5, 0.0);
            uint2 a = min(uint2(at), from - 1u), b = min(a + 1u, from - 1u);
            float2 f = at - float2(a);
            float4 top = lerp(_spineBackdropA[a], _spineBackdropA[uint2(b.x, a.y)], f.x);
            float4 bottom = lerp(_spineBackdropA[uint2(a.x, b.y)], _spineBackdropA[b], f.x);
            _spineBackdropB[_tid.xy] = lerp(top, bottom, f.y);
        }
        """;
}
