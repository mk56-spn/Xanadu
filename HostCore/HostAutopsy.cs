using System;
using System.IO;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS.Systems;
using Xanadu.Rendering;

namespace Xanadu.Host;

/// <summary>
/// The frame autopsy recorder, its CPU sampler and the launch breakdown: every launch is recorded for the Autopsy
/// tool and saved when the window closes; a shot run leaves the last real launch alone unless <c>XANADU_AUTOPSY=1</c>.
/// </summary>
internal sealed class HostAutopsy : IDisposable
{
    [DllImport("libc", EntryPoint = "gettid")]
    private static extern int GetThreadId();

    private readonly Autopsy.AutopsyRecorder? _recorder;
    private readonly Autopsy.CpuSampler? _sampler;
    private readonly string _app;
    private bool _launchSaved;

    public HostAutopsy(string title, bool records, bool shot, Func<int> refreshRate, VulkanMemoryBudget memory, Action quit)
    {
        _app = AutopsyName(title);
        if (records && (!shot || Environment.GetEnvironmentVariable("XANADU_AUTOPSY") == "1"))
        {
            _recorder = new Autopsy.AutopsyRecorder(_app, 1000f / refreshRate(), OperatingSystem.IsLinux() ? GetThreadId() : 0, memory);
            GpuTimes.FrameTimed = _recorder.AddGpu;
            _sampler = Autopsy.CpuSampler.Start(_app);
            _recorder.HasTrace = _sampler is not null;
            AppDomain.CurrentDomain.UnhandledException += (_, _) => SaveRecorder();
        }
        AppDomain.CurrentDomain.ProcessExit += (_, _) => SaveLaunch();
        Console.CancelKeyPress += (_, _) => SaveLaunch();
        Xanadu.Core.Diagnostics.LaunchTrace.Settled += () =>
        {
            SaveLaunch();
            if (Environment.GetEnvironmentVariable("XANADU_LAUNCH_EXIT") == "1")
                quit();
        };
    }

    /// <summary>The frame number of the last recorded frame; null when not recording.</summary>
    public long? Number => _recorder?.Number;

    public void BeginFrame() => _recorder?.BeginFrame();

    public void AddUpdate(double ms) => _recorder?.AddUpdate(ms);

    public void AddDraw(double ms, double acquireMs) => _recorder?.AddDraw(ms, acquireMs);

    public void Sample(SystemRoot systems) => _recorder?.SampleSystems(systems);

    /// <summary>Once a launch: when it settles, or as the window closes before it did.</summary>
    private void SaveLaunch()
    {
        if (_launchSaved)
            return;
        _launchSaved = true;
        Autopsy.LaunchStore.Save(_app);
    }

    private void SaveRecorder()
    {
        if (_recorder is null)
            return;
        try
        {
            Autopsy.AutopsyStore.Save(_recorder.Snapshot());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Frame autopsy not saved: {exception.Message}");
        }
    }

    /// <summary>"Xanadu" is the game; "Xanadu Labs" is "labs".</summary>
    private static string AutopsyName(string title)
    {
        string name = title.StartsWith("Xanadu ", StringComparison.Ordinal) ? title["Xanadu ".Length..] : title == "Xanadu" ? "game" : title;
        return name.ToLowerInvariant().Replace(' ', '-');
    }

    /// <summary>Saves the autopsy and launch breakdown and stops the CPU sampler.</summary>
    public void Dispose()
    {
        SaveRecorder();
        SaveLaunch();
        _sampler?.Stop();
    }
}
