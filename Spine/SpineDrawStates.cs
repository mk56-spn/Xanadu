using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using XSlang.Compiler;
using BlendFactor = MoonWorks.Graphics.BlendFactor;
using BlendOp = MoonWorks.Graphics.BlendOp;

namespace Xanadu.Spine;

/// <summary>The fixed-function states a look's draws are made with.</summary>
internal static class SpineDrawStates
{
    public static DepthStencilState Depth(bool hasDepth, bool writeDepth, SpineStencilMode stencil)
    {
        if (!hasDepth && stencil == SpineStencilMode.None)
            return DepthStencilState.Disable;

        var ds = new DepthStencilState
        {
            EnableDepthTest = hasDepth,
            EnableDepthWrite = hasDepth && writeDepth,
            CompareOp = CompareOp.LessOrEqual,
            EnableStencilTest = stencil != SpineStencilMode.None,
            CompareMask = 0xFF,
            WriteMask = 0xFF,
        };

        if (stencil == SpineStencilMode.Volume)
        {
            ds.FrontStencilState = new StencilOpState { CompareOp = CompareOp.Always, PassOp = StencilOp.IncrementAndWrap, FailOp = StencilOp.Keep, DepthFailOp = StencilOp.Keep };
            ds.BackStencilState = new StencilOpState { CompareOp = CompareOp.Always, PassOp = StencilOp.DecrementAndWrap, FailOp = StencilOp.Keep, DepthFailOp = StencilOp.Keep };
        }
        else if (stencil == SpineStencilMode.Equal)
        {
            var st = new StencilOpState { CompareOp = CompareOp.Equal, PassOp = StencilOp.Keep, FailOp = StencilOp.Keep, DepthFailOp = StencilOp.Keep };
            ds.FrontStencilState = st;
            ds.BackStencilState = st;
        }
        else if (stencil == SpineStencilMode.NotEqual)
        {
            var st = new StencilOpState { CompareOp = CompareOp.NotEqual, PassOp = StencilOp.Keep, FailOp = StencilOp.Keep, DepthFailOp = StencilOp.Keep };
            ds.FrontStencilState = st;
            ds.BackStencilState = st;
        }
        else if (stencil == SpineStencilMode.Clear)
        {
            var st = new StencilOpState { CompareOp = CompareOp.Always, PassOp = StencilOp.Zero, FailOp = StencilOp.Zero, DepthFailOp = StencilOp.Zero };
            ds.FrontStencilState = st;
            ds.BackStencilState = st;
        }
        return ds;
    }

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
