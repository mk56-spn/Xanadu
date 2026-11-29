using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xanadu.Core.Rendering;
using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>
/// The Slang half of a canvas effect (the pipelines make the GPU half): compiled now, or off the frame for what can
/// wait, one at a time in the order asked. A shader that doesn't compile logs why and comes back null.
/// </summary>
internal sealed class EffectLoader
{
    private readonly Dictionary<string, Task<CompiledShader?>> _waiting = [];
    private Task _last = Task.CompletedTask;

    /// <summary>What <paramref name="compile"/> made off the frame for <paramref name="key"/>; false while it is at it.</summary>
    public bool TryTake(string key, Func<CompiledShader?> compile, out CompiledShader? compiled)
    {
        if (!_waiting.TryGetValue(key, out Task<CompiledShader?>? task))
        {
            _waiting[key] = task = _last.ContinueWith(_ => compile(), TaskScheduler.Default);
            _last = task;
        }

        compiled = task.IsCompleted ? task.Result : null;
        if (!task.IsCompleted)
            return false;
        _waiting.Remove(key);
        return true;
    }

    /// <summary>Drops what was asked for, so it is compiled afresh.</summary>
    public void Forget(string key) => _waiting.Remove(key);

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
    public static CompiledShader? Shipped(string path, string? shadeWith)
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
