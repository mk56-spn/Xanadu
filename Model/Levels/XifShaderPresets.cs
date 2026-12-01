using System.Collections.Generic;
using Xanadu.Core.Items;

namespace Xanadu.Model.Levels;

/// <summary>
/// Built-in 1-click shader swatches for character parts, props, and effects
/// (Docs/animator-for-dummies.md D4). Each swatch combines composable layers from
/// <see cref="CommonShaders.Layers"/> with tuned defaults.
/// </summary>
public static class XifShaderPresets
{
    public static readonly IReadOnlyList<XifShaderPreset> All =
    [
        new("MATTE CEL", new XifShaderRef(),
            [CommonShaders.CelShadeLayer, CommonShaders.DepthShadeLayer, CommonShaders.OutlineLayer],
            new Dictionary<string, float[]>
            {
                ["cel_bands"] = [0f],
                ["cel_split"] = [0.45f],
                ["outline_width"] = [0.055f],
            }),

        new("DARK BACK LIMB", new XifShaderRef(),
            [CommonShaders.CelShadeLayer, CommonShaders.DepthShadeLayer, CommonShaders.OutlineLayer],
            new Dictionary<string, float[]>
            {
                ["depth_darken"] = [0.65f],
                ["depth_desat"] = [0.5f],
                ["cel_split"] = [0.55f],
                ["outline_width"] = [0.05f],
            }),

        new("SHINY BLADE", new XifShaderRef(),
            [CommonShaders.CelShadeLayer, CommonShaders.GlossBandLayer, CommonShaders.RimLightLayer],
            new Dictionary<string, float[]>
            {
                ["cel_bands"] = [1f],
                ["gloss_width"] = [0.16f],
                ["gloss_strength"] = [0.85f],
                ["rim_strength"] = [0.9f],
            }),

        new("GLOWING VISOR", new XifShaderRef(),
            [CommonShaders.GlossBandLayer, CommonShaders.RimLightLayer, CommonShaders.HitFlashLayer],
            new Dictionary<string, float[]>
            {
                ["gloss_strength"] = [0.9f],
                ["flash_amount"] = [0.35f],
                ["flash_speed"] = [4f],
                ["flash_colour"] = [0.45f, 0.95f, 1f, 1f],
            }),

        new("CLOTH GRAIN", new XifShaderRef(),
            [CommonShaders.CelShadeLayer, CommonShaders.NoiseGrainLayer, CommonShaders.DepthShadeLayer],
            new Dictionary<string, float[]>
            {
                ["grain_scale"] = [10f],
                ["grain_strength"] = [0.18f],
                ["cel_softness"] = [0.08f],
            }),

        new("COMIC HALFTONE", new XifShaderRef(),
            [CommonShaders.CelShadeLayer, CommonShaders.HalftoneLayer, CommonShaders.OutlineLayer],
            new Dictionary<string, float[]>
            {
                ["halftone_spacing"] = [9f],
                ["halftone_amount"] = [0.5f],
                ["outline_width"] = [0.065f],
            }),

        new("SLASH SMEAR", new XifShaderRef(),
            [CommonShaders.SmearFadeLayer, CommonShaders.HitFlashLayer],
            new Dictionary<string, float[]>
            {
                ["smear_fade"] = [0.8f],
                ["smear_streaks"] = [7f],
                ["flash_amount"] = [0.45f],
                ["flash_speed"] = [0f],
            }),

        new("PLAIN (RESET)", new XifShaderRef(), [], new Dictionary<string, float[]>()),
    ];
}
