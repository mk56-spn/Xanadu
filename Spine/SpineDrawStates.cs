using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using XSlang.Compiler;
using BlendFactor = MoonWorks.Graphics.BlendFactor;
using BlendOp = MoonWorks.Graphics.BlendOp;

namespace Xanadu.Spine;

/// <summary>The fixed-function states a look's draws are made with.</summary>
internal static class SpineDrawStates
{
    public static DepthStencilState Depth(bool hasDepth, bool writeDepth) => !hasDepth ? DepthStencilState.Disable : new DepthStencilState
    {
        EnableDepthTest = true,
        EnableDepthWrite = writeDepth,
        CompareOp = CompareOp.LessOrEqual,
    };

    /// <summary>A look's colour is straight for Mix and Add: its alpha scales the colour, and goes into the target's own alpha
    /// unscaled. MoonWorks' states scale the alpha by itself too.</summary>
    public static ColorTargetBlendState Blend(MergeBlend blend) => blend switch
    {
        MergeBlend.Mix => ColorTargetBlendState.NonPremultipliedAlphaBlend with { SrcAlphaBlendFactor = BlendFactor.One },
        MergeBlend.Premultiplied => ColorTargetBlendState.PremultipliedAlphaBlend,
        MergeBlend.Add => ColorTargetBlendState.Additive with { SrcAlphaBlendFactor = BlendFactor.One },
        MergeBlend.Multiply => new ColorTargetBlendState
        {
            EnableBlend = true,
            SrcColorBlendFactor = BlendFactor.DstColor,
            DstColorBlendFactor = BlendFactor.Zero,
            ColorBlendOp = BlendOp.Add,
            SrcAlphaBlendFactor = BlendFactor.One,
            DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
            AlphaBlendOp = BlendOp.Add,
        },
        MergeBlend.Max => new ColorTargetBlendState
        {
            EnableBlend = true,
            SrcColorBlendFactor = BlendFactor.One,
            DstColorBlendFactor = BlendFactor.One,
            ColorBlendOp = BlendOp.Max,
            SrcAlphaBlendFactor = BlendFactor.One,
            DstAlphaBlendFactor = BlendFactor.One,
            AlphaBlendOp = BlendOp.Max,
        },
        _ => ColorTargetBlendState.Opaque,
    };
}
