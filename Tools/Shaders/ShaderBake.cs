using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Rendering.Text;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// <c>--bake=&lt;folder&gt;</c>, the build's last step (Xanadu.ShaderTool.csproj): what the tool's own launch would compile
/// whatever it opens (its world, the library a game is made with, the canvas and the effects it draws with, the font tables),
/// made into a folder
/// <see cref="BakedFiles"/> reads. Then the graphics driver builds the engine's programs from that, into the same folder,
/// so no game waits for them. It needs no window, and what the driver built of the same code last time is taken from there. With
/// no GPU to ask, or another driver later, a launch builds what it lacks itself.
/// </summary>
internal static class ShaderBake
{
    /// <summary>The effects the tool draws itself with, beside its world.</summary>
    private static readonly string[] Effects =
        ["Assets/Shaders/Engine/canvas", "Assets/Shaders/Editor/probe_lanes", "Assets/Shaders/Misc/ShaderBackground", "Assets/Shaders/Ui/window_icon"];

    /// <summary>Where under the caches' folder each kind of file is, for none to be named the same.</summary>
    private static readonly string[] Kept = ["shader_cache_slang/_flat", "shader_cache_slang/spine_plans", "shader_cache_slang/modules/store", "font_cache", Pipelines];

    private const string Pipelines = "spine_pipelines";

    public static void Run(string folder)
    {
        var took = Stopwatch.StartNew();
        folder = Path.GetFullPath(folder);
        string making = folder + ".making";
        if (Directory.Exists(making))
            Directory.Delete(making, recursive: true);
        HostRoots.Use();
        GamePaths.UseRoots(GamePaths.GameFolder, making);
        // Before anything starts a thread: it sets the C environment.
        HostBeforeDevice.Install();
        HostRoots.UseCompiler();
        // Compiled whole, not taken from the last build: a program found there wouldn't say which modules a game's code needs.
        string? last = BakedFiles.Folder;
        BakedFiles.Folder = null;
        if (last is not null)
            SpinePlaces.Begin(last);
        SlangShaders.CacheKeptVersions = int.MaxValue;
        ShaderConstants.Use(SlangShaders.LoadConstants());
        ShaderChains.Use(SlangShaders.LoadChains());
        Task<SpinePlan> ide = Task.Run(IdeAhead.Compile);
        Task<SpinePlan[]> library = Task.Run(LibraryGame.Compile);
        Task.WaitAll([
            FontTables.Made,
            ide,
            library,
            Task.Run(CanvasPipelines.CompileOwn),
            .. Effects.Select(effect => Task.Run(() => EffectLoader.Shipped(effect, null))),
        ]);

        double compiled = took.Elapsed.TotalSeconds;
        BakedFiles.Folder = last;
        Drive([ide.Result, .. library.Result], Path.Combine(making, Pipelines));

        string flat = Path.Combine(making, BakedFiles.Name);
        Directory.CreateDirectory(flat);
        foreach (string kind in Kept.Select(kind => Path.Combine(making, kind)).Where(Directory.Exists))
            foreach (string file in Directory.EnumerateFiles(kind))
                File.Move(file, Path.Combine(flat, Path.GetFileName(file)));
        SpinePlaces.Keep(flat);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.Move(flat, folder);
        Directory.Delete(making, recursive: true);
        FileInfo[] made = new DirectoryInfo(folder).GetFiles();
        Console.WriteLine($"Baked the shader tool's own shaders and fonts: {made.Length} files, {made.Sum(file => file.Length) >> 20} MB, {took.Elapsed.TotalSeconds:0.0} s ({compiled:0.0} s of it compiling, the rest the driver's)");
    }

    /// <summary>Has the driver build every program of <paramref name="plans"/>, kept in <paramref name="folder"/>.</summary>
    private static void Drive(IReadOnlyList<SpinePlan> plans, string folder)
    {
        try
        {
            DeviceLayer.StartFarm();
            using var device = GraphicsDevice.WithoutWindow(ShaderFormat.SPIRV);
            DeviceLayer.Announce();
            SpinePipelineCache.Root = folder;
            SpineAhead.Use(device);
            foreach (SpinePlan plan in plans)
                SpinePipelineCache.Build(device, plan);
        }
        catch (Exception exception)
        {
            Console.WriteLine($"The engine's shaders aren't built for the GPU ({exception.Message}): the first launch does it");
        }
    }
}
