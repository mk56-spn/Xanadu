using System.Collections.Generic;

namespace Xanadu.Core.Items;

/// <summary>
/// A named 1-click shader swatch bundle: base shader, stacked layers, tuned uniform defaults,
/// and fit flag. Applied to a <see cref="Xif"/> as a single edit via <see cref="Apply"/>.
/// </summary>
public sealed record XifShaderPreset(
    string Name,
    XifShaderRef Shader,
    IReadOnlyList<string> Layers,
    IReadOnlyDictionary<string, float[]> Params,
    bool Fit = false)
{
    /// <summary>Applies this preset to <paramref name="item"/>; returns whether anything changed.</summary>
    public bool Apply(Xif item)
    {
        var next = new XifShader
        {
            Shader = Shader.Copy(),
            Fit = Fit,
            Layers = [.. Layers],
        };
        foreach (KeyValuePair<string, float[]> entry in Params)
            next.Params[entry.Key] = (float[])entry.Value.Clone();

        XifShader? existing = item.Get<XifShader>();
        if (existing is not null && existing.Same(next))
            return false;

        if (existing is not null)
            item.Modules.Remove(existing);
        if (!next.Shader.IsNone || next.Layers.Count > 0 || next.Params.Count > 0 || next.Fit)
            item.Modules.Add(next);
        return true;
    }
}
