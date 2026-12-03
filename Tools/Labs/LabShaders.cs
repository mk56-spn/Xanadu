using System.IO;
using Xanadu.Slang;

namespace Xanadu.Labs;

/// <summary>SPIR-V for the lab's own shader modules (Tools/Labs/Shaders).</summary>
internal static class LabShaders
{
    /// <summary>The module's path next to the exe.</summary>
    public static string Module(string file) => Path.Combine(AppContext.BaseDirectory, "Shaders", file);

    /// <summary>
    /// SPIR-V for one entry, kept in the shader cache by a hash of the module
    /// and the entry: modules with many entries would stall a tab for seconds
    /// each time it opens if every entry compiled fresh.
    /// </summary>
    public static byte[] Cached(string module, string entry, string stage) => SlangShaders.Compile(module, entry, stage);
}
