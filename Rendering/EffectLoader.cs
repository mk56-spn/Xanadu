using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xanadu.Core.Rendering;
using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>
/// The Slang half of a canvas effect (the pipelines make the GPU half), run by the <see cref="ShaderQueue"/>'s workers.
/// A shader that doesn't compile logs why and comes back null.
/// </summary>
internal static class EffectLoader
{
    private static readonly ConcurrentDictionary<string, Task<CompiledShader?>> Prewarmed = new(StringComparer.Ordinal);

    /// <summary>Starts compiling a shipped effect on the thread pool (pure CPU/cache) so it overlaps with SDL/Vulkan startup.</summary>
    public static void PrewarmShipped(string path) =>
        Prewarmed.TryAdd(path, Task.Run(() => LoadShipped(path, null)));

    /// <summary>A level shader's own code.</summary>
    public static CompiledShader? Code(string name, string source, string? shadeWith)
    {
        try
        {
            return SlangShaders.CompileEffectBody(name, source, shadeWith);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Shader {name} failed to compile; drawing plain.\n{exception.Message}");
            return null;
        }
    }

    /// <summary>The shipped effect at a path in the game folder, or the layers a <see cref="ShaderLayersKey"/> names, stitched.</summary>
    public static CompiledShader? Shipped(string path, string? shadeWith) =>
        shadeWith is null && Prewarmed.TryRemove(path, out Task<CompiledShader?>? task)
            ? task.GetAwaiter().GetResult()
            : LoadShipped(path, shadeWith);

    private static CompiledShader? LoadShipped(string path, string? shadeWith)
    {
        try
        {
            if (!ShaderLayersKey.TryParse(path, out string[] layers))
            {
                // Its files as one body, written as level shaders are: the same wrapper calls its shade.
                return SlangShaders.CompileEffectBody(path, Body(path), shadeWith);
            }

            var sources = new List<(string, string)>(layers.Length);
            foreach (string layer in layers)
                sources.Add((layer, Body(layer)));
            return SlangShaders.CompileEffectBody(path, ShaderLayers.Stitch(sources), shadeWith);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Shader {path} failed to compile; drawing plain.\n{exception.Message}");
            return null;
        }
    }

    private static string Body(string path)
    {
        string folder = GamePaths.Full(path);
        return ShaderStack.IsStack(folder)
            ? ShaderStack.Compose(path, ShaderStack.Read(folder))
            : throw new DirectoryNotFoundException($"Shader stack {path} not found.");
    }
}
