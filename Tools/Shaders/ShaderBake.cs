using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xanadu.Core.Storage;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Rendering.Text;
using Xanadu.Slang;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// <c>--bake=&lt;folder&gt;</c>, the build's last step (Xanadu.ShaderTool.csproj): what the tool's own launch would compile
/// whatever it opens (its world, the library a game is made with, the canvas and the effects it draws with, the font tables),
/// made into a folder
/// <see cref="BakedFiles"/> reads. It needs no window and no GPU, and what the last bake made of the same code is taken
/// from there. The driver's half stays with the launch: it depends on the machine.
/// </summary>
internal static class ShaderBake
{
    /// <summary>The effects the tool draws itself with, beside its world.</summary>
    private static readonly string[] Effects =
        ["Assets/Shaders/Engine/canvas", "Assets/Shaders/Editor/probe_lanes", "Assets/Shaders/Misc/ShaderBackground", "Assets/Shaders/Ui/window_icon"];

    /// <summary>Where under the caches' folder each kind of file is, for none to be named the same.</summary>
    private static readonly string[] Kept = ["shader_cache_slang/_flat", "shader_cache_slang/spine_plans", "shader_cache_slang/modules/store", "font_cache"];

    public static void Run(string folder)
    {
        var took = Stopwatch.StartNew();
        folder = Path.GetFullPath(folder);
        string making = folder + ".making";
        if (Directory.Exists(making))
            Directory.Delete(making, recursive: true);
        HostRoots.Use();
        GamePaths.UseRoots(GamePaths.GameFolder, making);
        HostRoots.UseCompiler();
        SlangShaders.CacheKeptVersions = int.MaxValue;
        ShaderConstants.Use(SlangShaders.LoadConstants());
        ShaderChains.Use(SlangShaders.LoadChains());
        Task.WaitAll([
            FontTables.Made,
            Task.Run(IdeAhead.Compile),
            Task.Run(LibraryGame.Compile),
            Task.Run(CanvasPipelines.CompileOwn),
            .. Effects.Select(effect => Task.Run(() => EffectLoader.Shipped(effect, null))),
        ]);

        string flat = Path.Combine(making, BakedFiles.Name);
        Directory.CreateDirectory(flat);
        foreach (string kind in Kept.Select(kind => Path.Combine(making, kind)).Where(Directory.Exists))
            foreach (string file in Directory.EnumerateFiles(kind))
                File.Move(file, Path.Combine(flat, Path.GetFileName(file)));
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.Move(flat, folder);
        Directory.Delete(making, recursive: true);
        FileInfo[] made = new DirectoryInfo(folder).GetFiles();
        Console.WriteLine($"Baked the shader tool's own shaders and fonts: {made.Length} files, {made.Sum(file => file.Length) >> 20} MB, {took.Elapsed.TotalSeconds:0.0} s");
    }
}
