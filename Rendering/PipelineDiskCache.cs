using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xanadu.Slang;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering;

/// <summary>
/// Built pipelines kept on disk (the device layer reads and writes them, <see cref="DeviceLayer.CacheNext"/>), one folder
/// per effect and compiled version: <c>user://pipeline_cache/&lt;effect&gt;/&lt;version&gt;/</c>. Making a version's
/// folder deletes the effect's other versions, so an edited stack never leaves its old pipelines behind.
/// </summary>
internal static class PipelineDiskCache
{
    /// <summary>The cache's root; null (or no device layer) keeps nothing.</summary>
    public static string? Root { get; set; }

    private static readonly object Lock = new();

    /// <summary>The folder for this effect's compiled version, made now, its older versions gone; null when nothing is kept.</summary>
    public static string? Folder(string effect, CompiledShader compiled)
    {
        if (Root is not { } root || !DeviceLayer.CachesPipelines)
            return null;
        string owner = Path.Combine(root, Safe(effect));
        string version = Path.Combine(owner, Version(compiled));
        lock (Lock)
        {
            try
            {
                if (Directory.Exists(version))
                    return version;
                if (Directory.Exists(owner))
                    foreach (string old in Directory.GetDirectories(owner))
                        Directory.Delete(old, recursive: true);
                Directory.CreateDirectory(version);
                return version;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Pipeline cache: {exception.Message}");
                return null;
            }
        }
    }

    /// <summary>A pipeline's file name in its folder, from what tells it apart (its pass, targets, blend…).</summary>
    public static string FileName(string pipeline) => Hash(Encoding.UTF8.GetBytes(pipeline))[..20] + ".bin";

    /// <summary>A hash of every stage the effect compiled: any change to the code, a new version.</summary>
    private static string Version(CompiledShader compiled)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(compiled.Spirv);
        if (compiled.Vertex is { } vertex)
            hash.AppendData(vertex.Spirv);
        if (compiled.Build is { } build)
            foreach (CompiledPass pass in build.Passes)
            {
                hash.AppendData(pass.Shader.Spirv);
                if (pass.Drawn is { } drawn)
                {
                    hash.AppendData(drawn.Vertex.Spirv);
                    hash.AppendData(drawn.Fragment.Spirv);
                }
            }
        return Convert.ToHexString(hash.GetHashAndReset())[..24];
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>An effect's name as one folder: <c>Assets/Shaders/Lab/vis@shipped</c> → <c>Lab_vis@shipped</c>.</summary>
    private static string Safe(string effect)
    {
        string name = effect.StartsWith("Assets/Shaders/", StringComparison.Ordinal) ? effect["Assets/Shaders/".Length..] : effect;
        string safe = new([.. name.Select(c => char.IsLetterOrDigit(c) || c is '@' or '-' or '.' ? c : '_')]);
        return safe.Length > 120 ? safe[..80] + "_" + Hash(Encoding.UTF8.GetBytes(effect))[..16] : safe;
    }
}
