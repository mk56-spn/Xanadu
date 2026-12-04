using System.Collections.Generic;
using Xanadu.Core.Items;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// What a Xif node's common shader is handed for one run of triangles: its own settings, the shape's size for
/// settings tagged <c>[Fit]</c>, its unit and seed, and the rig values (<see cref="XifRigContext"/>).
/// </summary>
internal static class XifShaderValues
{
    private static readonly Dictionary<string, (string Name, Vector4 Default, int Channels)[]> Fitted = [];

    /// <summary>Starts a run of <paramref name="shader"/> on <paramref name="canvas"/> with every value it takes.</summary>
    public static void Select(IRectCanvas canvas, string shader, XifShader? settings, Vector2 halfSize, float unit, uint seed,
        in XifRigContext context)
    {
        canvas.SelectCommonShader(shader);
        canvas.NewRun();
        if (settings is not null)
        {
            foreach (KeyValuePair<string, float[]> param in settings.Params)
            {
                float[] v = param.Value;
                if (v.Length == 0)
                    continue;
                var value = new Vector4(v[0], v.Length > 1 ? v[1] : 0f, v.Length > 2 ? v[2] : 0f, v.Length > 3 ? v[3] : 0f);
                canvas.SetShaderValue(param.Key, value, Math.Min(v.Length, 4));
            }
        }
        // Fitted, the [Fit] settings take x and y from the shape, keeping the rest.
        if (settings is { Fit: true } && halfSize != Vector2.Zero)
        {
            foreach ((string name, Vector4 fallback, int channels) in FittedOf(shader))
            {
                // z and w are the item's, or else the shader's own.
                float[] kept = settings.Params.TryGetValue(name, out float[]? set) ? set : [];
                var value = new Vector4(halfSize.X, halfSize.Y,
                    kept.Length > 2 ? kept[2] : fallback.Z, kept.Length > 3 ? kept[3] : fallback.W);
                canvas.SetShaderValue(name, value, channels);
            }
        }
        canvas.SetShaderValue(CanvasMaterial.Unit, new Vector4(unit, 0f, 0f, 0f), 1);
        canvas.SetShaderValue("xif_seed", new Vector4(seed, 0f, 0f, 0f), 1);
        XifRigContext.Apply(canvas, context);
    }

    /// <summary>The settings a shader tags <c>[Fit]</c>, with their defaults, as the host's compiler reports them; kept per shader.</summary>
    private static (string Name, Vector4 Default, int Channels)[] FittedOf(string shader)
    {
        if (Fitted.TryGetValue(shader, out (string, Vector4, int)[]? known))
            return known;
        var found = new List<(string, Vector4, int)>();
        if (Xanadu.Ui.Systems.HostPlatform.DescribeMaterial?.Invoke(new CanvasMaterial(shader)) is { } described)
        {
            foreach (MaterialParam param in described)
            {
                if (param.Fit)
                    found.Add((param.Name, param.Default, param.Channels));
            }
        }
        return Fitted[shader] = [.. found];
    }
}
