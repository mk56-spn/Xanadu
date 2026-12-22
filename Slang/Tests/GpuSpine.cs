using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using NUnit.Framework;
using MoonWorks;
using MoonWorks.Graphics;
using Xanadu.Spine;
using Xanadu.Spine.Device;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// One hidden MoonWorks game for the tests that run a Spine world on the GPU: its device lives on a background game
/// thread, and tests hand it work to run there and wait for the result. Made once a process (SDL and the GPU device
/// are made and torn down once); a machine without the Linux device layer or MoonWorks native libraries skips them.
/// </summary>
internal static class GpuSpine
{
    private static readonly Lazy<CapGame?> Shared = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);
    private static string? _unavailable;

    /// <summary>The game whose device the tests run on; NUnit reports the test skipped when there is none.</summary>
    public static CapGame Require() =>
        Shared.Value ?? throw new IgnoreException(_unavailable ?? "no GPU device is available for the Spine world tests.");

    private static CapGame? Start()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(Path.Combine(AppContext.BaseDirectory, "libxanadu_device.so")))
        {
            _unavailable = "These Spine world tests need the Linux device layer and MoonWorks native libraries.";
            return null;
        }
        try
        {
            SpineBackend.LibraryPath = ShippedLibrary.Path;
            DeviceLayer.Install();
            var game = new CapGame();
            var thread = new Thread(game.Run) { IsBackground = true, Name = "spine GPU tests" };
            thread.Start();
            return game;
        }
        catch (Exception error)
        {
            _unavailable = $"No GPU device for the Spine world tests: {error.Message}";
            return null;
        }
    }

    /// <summary>A hidden MoonWorks game kept running on its own thread; <see cref="Run{T}"/> executes work on that thread.</summary>
    internal sealed class CapGame : Game
    {
        private readonly BlockingCollection<Action<GraphicsDevice>> _jobs = [];
        private volatile bool _stop;

        public CapGame() : base(
            new AppInfo("Xanadu", "Spine world tests"),
            new WindowCreateInfo("Spine world tests", 64, 64, ScreenMode.Windowed),
            FramePacingSettings.CreateUncapped(1000, 1),
            ShaderFormat.SPIRV) { }

        /// <summary>
        /// <see cref="Run{T}(Func{GraphicsDevice, T})"/> for a world of <paramref name="plan"/>: the driver builds its
        /// pipelines on the caller's thread first, so the game thread, which every test shares, only loads them.
        /// </summary>
        public T Run<T>(SpinePlan plan, Func<GraphicsDevice, T> work) => Run([plan], work);

        /// <summary>The same for a test that loads several plans.</summary>
        public T Run<T>(SpinePlan[] plans, Func<GraphicsDevice, T> work)
        {
            foreach (SpinePlan plan in plans)
                SpinePipelineCache.Warm(GraphicsDevice, plan);
            return Run(work);
        }

        /// <summary>Runs <paramref name="work"/> on the game thread with its device and waits for the result.</summary>
        public T Run<T>(Func<GraphicsDevice, T> work)
        {
            T? result = default;
            Exception? caught = null;
            using var done = new ManualResetEventSlim(false);
            _jobs.Add(device =>
            {
                try { result = work(device); }
                catch (Exception error) { caught = error; }
                finally { done.Set(); }
            });
            done.Wait();
            if (caught is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(caught);
            return result!;
        }

        public void Stop() => _stop = true;

        protected override bool ShowsWindow => false;
        protected override void Step() { }
        protected override void Update(TimeSpan delta) { }

        protected override void Draw(double alpha)
        {
            if (_stop)
            {
                Quit();
                return;
            }
            if (_jobs.TryTake(out Action<GraphicsDevice>? job, 2))
                job(GraphicsDevice);
        }
    }
}
