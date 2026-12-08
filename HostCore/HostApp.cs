using System.Collections.Generic;
using System.IO;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using MoonWorks;
using MoonWorks.Graphics;
using SDL3;
using Xanadu.Core.Storage;
using Xanadu.Host.Input;
using Xanadu.Rendering;
using Xanadu.Rendering.Text;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;
using Xanadu.Ui.Terminal;
using Color = Xanadu.Core.Maths.Color;
using CommandBuffer = MoonWorks.Graphics.CommandBuffer;
using MwColor = MoonWorks.Graphics.Color;

namespace Xanadu.Host;

/// <summary>
/// What every MoonWorks exe shares (Docs/host.md): the window, the
/// 1920×1080 frame drawn by the host's canvas renderer and blitted to the
/// window, fonts, keyboard, pointer and text input, the shader library, vsync,
/// F12 screenshots and <c>--shot</c>. The host owns the UI (<see cref="UiRoot"/>):
/// every exe gets the same UI systems and the F1 frame rate, F3 ECS and F4 UI tree
/// overlays without wiring them. An exe owns its own root, on the same store, and
/// hands it over with <see cref="UseSystems"/>; the UI steps it after input and
/// before layout.
/// </summary>
/// <remarks>
/// Swapchain textures can't be read back, so everything draws into
/// <see cref="Target"/> first; screenshots read that.
/// </remarks>
internal abstract class HostApp : Game
{
    protected const uint Width = 1920, Height = 1080;
    private const TextureFormat TargetFormat = TextureFormat.R8G8B8A8Unorm;

    private readonly HostWindowOptions _window;
    private readonly HostClock _clock = new();
    private int _frames;
    private bool _screenshotRequested;
    private string? _requestedShot;
    private readonly HostFrameProbe? _probe;
    private readonly HostFramePhases _phases = new();
    private readonly Autopsy.AutopsyRecorder? _autopsy;
    private readonly Autopsy.CpuSampler? _sampler;

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "gettid")]
    private static extern int GetThreadId();
    private bool _drawnSinceUpdate = true;

    /// <summary>Shown while the host and the exe load; let go once the first real frame is drawn.</summary>
    private HostSplash? _splash;

    protected Texture Target { get; }
    protected CanvasTree Canvas { get; } = new();
    protected CanvasRenderer Renderer { get; }
    protected HostText Text { get; }
    protected HostKeyboard Keyboard { get; }
    protected HostPointer Pointer { get; }
    private readonly ShaderInput _shaderInput;
    protected HostTextInput TextInput { get; }
    protected HostFps Fps { get; } = new();

    private readonly VulkanMemoryBudget _gpuMemory = new();
    protected EntityStore Entities { get; } = new();

    /// <summary>The host's UI; null with <see cref="HostUi.None"/>.</summary>
    private readonly UiRoot? _ui;

    private readonly SystemRoot _sessions; // every open shader editor, the tool's and the docs': stepped after the UI's frame
    private readonly HostAnimatedIcon? _animatedIcon;

    /// <summary>
    /// The text terminal's commands (Ctrl+`). The host adds its own (vsync,
    /// frame cap, window mode…); an exe adds whatever it wants to be told.
    /// </summary>
    protected TerminalCommands Terminal { get; } = new();

    /// <summary>True while the terminal is down: it has the keyboard, so exes hold their shortcuts back.</summary>
    protected bool TerminalOpen => _ui?.Terminal?.IsOpen ?? false;

    private bool _vsync = true;

    /// <summary>
    /// <c>XANADU_TERMINAL="vsync off;maxfps 144"</c>: lines run at launch, once the exe has
    /// added its commands, with the terminal left down to show what they said.
    /// </summary>
    private string? _startupLines;
    private int _maxFps;

    /// <summary>The canvas the host's UI draws with, for exe systems that draw alongside it.</summary>
    protected IRectCanvas UiCanvas => _ui!.Canvas;

    /// <summary>Hands the exe's own root to the UI's frame: run after UI input, before layout. The exe keeps owning it.</summary>
    protected void UseSystems(SystemRoot systems) => _ui!.Run(systems);

    /// <summary>The TIME effects see, and UI motion runs on (<see cref="HostClock"/>).</summary>
    protected float Seconds => _clock.Seconds;

    /// <summary>Runs before any instance's base constructor makes the graphics device, which is when the layers must be in place.</summary>
    static HostApp()
    {
        Xanadu.Core.Diagnostics.LaunchTrace.Mark("host static init (Main has run)");
        Xanadu.Core.Diagnostics.LaunchTrace.Step("native layers (GPU timing, device layer)");
        HostBeforeDevice.Install();
        Xanadu.Core.Diagnostics.LaunchTrace.Step("SDL + window + graphics device (MoonWorks Game)");
    }

    protected HostApp(string title, HostWindowOptions window, HostUi ui = HostUi.Standard) : base(
        new AppInfo("Xanadu", title),
        new WindowCreateInfo(title, window.Width, window.Height, ScreenMode.Windowed),
        FramePacingSettings.CreateCapped(60, 1),
        ShaderFormat.SPIRV,
        debugMode: Environment.GetEnvironmentVariable("XANADU_GPU_DEBUG") == "1")
    {
        Xanadu.Core.Diagnostics.LaunchTrace.Step("frame target");
        _window = window;
        DeviceLayer.Announce();
        Target = Texture.Create2D(GraphicsDevice, "frame", Width, Height, TargetFormat,
            TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
        Xanadu.Core.Diagnostics.LaunchTrace.Step("roots, icon, splash");
        HostRoots.Use();
        PipelineDiskCache.Root = GamePaths.Full("user://pipeline_cache");
        HostWindowIcon.Apply(MainWindow.Handle);
        // The window is up from here: everything below loads behind the splash.
        _splash = new HostSplash(GraphicsDevice, MainWindow);
        _splash.Show(0f, force: true);
        Xanadu.Core.Diagnostics.LaunchTrace.Step("shader library constants + chains");
        SlangShaders.LibraryPath = Xanadu.Slang.Spine.SpineBackend.LibraryPath = GamePaths.Full("Assets/Shaders/Library");
        ShaderConstants.Use(SlangShaders.LoadConstants());
        ShaderChains.Use(SlangShaders.LoadChains());
        SlangShaders.CacheFolder = GamePaths.Full("user://shader_cache_slang");
        _splash.Show(0.1f);
        Xanadu.Core.Diagnostics.LaunchTrace.Step("canvas renderer + spine world");
        Renderer = new CanvasRenderer(GraphicsDevice, Canvas, TargetFormat, Width, Height, GamePaths.Full("Assets/Shaders/Spine"));
        _splash.Show(0.3f);
        Xanadu.Core.Diagnostics.LaunchTrace.Step("fonts + glyph atlas");
        Text = new HostText(GraphicsDevice, texture =>
        {
            ulong id = Canvas.MintHandle().Id;
            Renderer.Textures[id] = texture;
            return id;
        });
        Renderer.Glyphs = Text.Atlas;

        Xanadu.Core.Diagnostics.LaunchTrace.Step("input, platform, textures, icons");
        Keyboard = new HostKeyboard(Inputs.Keyboard);
        Pointer = new HostPointer(Inputs.Mouse, Keyboard)
        {
            Scale = new Vector2((float)Width / window.Width, (float)Height / window.Height),
        };
        _shaderInput = new ShaderInput(Pointer.ForShaders, Pointer.ForShaders, Keyboard, Pointer);
        _shaderInput.Declare();
        HostPlatform.Use(Canvas, () => new HostRectCanvas(Text), Keyboard, new CanvasServerItemFactory(loadsAssets: true), Fps);
        HostPlatform.Particles = Renderer.Particles;
        HostPlatform.GpuMemory = _gpuMemory;
        HostPlatform.FramePhases = _phases;
        HostFramePhases.Current = _phases;
        TextureServer.Use(new HostTextures(GraphicsDevice, Canvas, Renderer));
        UiIcons.Loader = UiIcons.FromResources;
        HostPlatform.GlyphStrip = atlas =>
        {
            Handle rid = Canvas.MintHandle();
            Renderer.Textures[rid.Id] = GlyphStrips.Build(GraphicsDevice, Text, atlas);
            return rid;
        };
        // The slow step on a cold shader cache: one shader at a time, the bar moving with each.
        Xanadu.Core.Diagnostics.LaunchTrace.Step("queue shipped shaders (they build behind the scenes)");
        Renderer.Pipelines.WaitForShaders = window.ShotPath is not null;
        Renderer.Pipelines.WarmShipped();
        HostPlatform.BackgroundWork = Renderer.Pipelines.Work;
        Xanadu.Core.Diagnostics.LaunchTrace.Step("materials, vsync, text input, editors, icon");
        HostMaterials.Use(Renderer);
        HostPlatform.ApplyVSync = ApplyVSync;
        ApplyVSync(true);
        HostPlatform.ApplyWindowMode = SetWindowMode;
        HostPlatform.TextEntry = TextInput = new HostTextInput(Entities, MainWindow);
        _sessions = new Tools.ShaderEditing.SessionSystems(Entities, Renderer, Inputs);
        _animatedIcon = ShowsWindow ? new HostAnimatedIcon(GraphicsDevice, MainWindow.Handle, Canvas, Renderer) : null;
        HostPlatform.MeasureMono = (text, size) => Text.Width(text, Xanadu.Rendering.Text.FontKind.Mono, size);
        _probe = HostFrameProbe.Enabled ? new HostFrameProbe() : null;

        Xanadu.Core.Diagnostics.LaunchTrace.Step("UI root");
        if (ui != HostUi.None)
        {
            _ui = new UiRoot(
                Entities,
                Canvas.RootHandle,
                Pointer,
                new Vector2(Width, Height),
                Keyboard,
                Pointer,
                tooltips: ui != HostUi.NoTooltips,
                terminal: Terminal);
            HostTerminal.AddCommands(this);
        }

        Xanadu.Core.Diagnostics.LaunchTrace.Step("autopsy recorder + CPU sampler");
        _startupLines = Environment.GetEnvironmentVariable("XANADU_TERMINAL");
        _splash.Show(0.9f, force: true);

        // Every launch is recorded for the Autopsy tool and saved when the window closes.
        // Shot runs (visual tests) leave the last real launch alone unless XANADU_AUTOPSY=1.
        if (RecordsAutopsy && (window.ShotPath is null || Environment.GetEnvironmentVariable("XANADU_AUTOPSY") == "1"))
        {
            string app = AutopsyName(title);
            _autopsy = new Autopsy.AutopsyRecorder(app, 1000f / RefreshRate(), OperatingSystem.IsLinux() ? GetThreadId() : 0, _gpuMemory);
            GpuTimes.FrameTimed = _autopsy.AddGpu;
            _sampler = Autopsy.CpuSampler.Start(app);
            _autopsy.HasTrace = _sampler is not null;
            AppDomain.CurrentDomain.UnhandledException += (_, _) => SaveAutopsy();
        }

        // The launch's own breakdown (DevTools LAUNCH): saved once loading settles, or at exit if it never does.
        _launchApp = AutopsyName(title);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { if (Xanadu.Core.Diagnostics.LaunchTrace.Active) Autopsy.LaunchStore.Save(_launchApp); };
        Console.CancelKeyPress += (_, _) => { if (Xanadu.Core.Diagnostics.LaunchTrace.Active) Autopsy.LaunchStore.Save(_launchApp); };
        Xanadu.Core.Diagnostics.LaunchTrace.Settled += () =>
        {
            Autopsy.LaunchStore.Save(_launchApp);
            if (Environment.GetEnvironmentVariable("XANADU_LAUNCH_EXIT") == "1")
                Quit();
        };
        Xanadu.Core.Diagnostics.LaunchTrace.Step($"exe constructor ({title})");
    }

    private readonly string _launchApp;

    /// <summary>The systems the frame autopsy times, one by one: the UI's, with the exe's root under its step.</summary>
    protected virtual SystemRoot? Systems => _ui;

    /// <summary>False for an exe whose launches shouldn't be recorded (the Autopsy tool itself).</summary>
    protected virtual bool RecordsAutopsy => true;

    /// <summary>"Xanadu" is the game; "Xanadu Labs" is "labs".</summary>
    private static string AutopsyName(string title)
    {
        string name = title.StartsWith("Xanadu ", StringComparison.Ordinal) ? title["Xanadu ".Length..] : title == "Xanadu" ? "game" : title;
        return name.ToLowerInvariant().Replace(' ', '-');
    }

    private void SaveAutopsy()
    {
        if (_autopsy is null)
            return;
        try
        {
            Autopsy.AutopsyStore.Save(_autopsy.Snapshot());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Frame autopsy not saved: {exception.Message}");
        }
    }

    /// <summary>Saves the next frame to <paramref name="path"/> and quits, for an exe that times its own shot.</summary>
    protected void RequestShot(string path) => _requestedShot = path;

    /// <summary>
    /// The exe's frame, with real seconds since the last one; the UI, and the exe's
    /// root inside it, have just run.
    /// </summary>
    protected abstract void Tick(float delta, float time);

    /// <summary>Before the host's systems run: input the exe feeds them (the animator's key presses).</summary>
    protected virtual void BeforeSystems(float delta) { }

    /// <summary>Where an F12 shot goes, and its name; the game uses its own naming.</summary>
    protected virtual string ScreenshotName() => $"Xanadu {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png";

    /// <summary>Tells the user about a screenshot; the game shows a toast.</summary>
    protected virtual void Notify(string message) => Console.WriteLine(message);

    /// <summary>
    /// Records GPU work the canvas will sample this frame (an exe's own
    /// offscreen passes), before the canvas renders.
    /// </summary>
    protected virtual void RenderOffscreen(CommandBuffer commands) { }

    /// <summary>Called when the window closes, before the host's own resources go.</summary>
    protected virtual void Shutdown() { }

    /// <summary>
    /// Vertical sync on: present on vblank, one update per display refresh.
    /// Off: mailbox (or immediate) presents, one update per frame, as fast as
    /// the machine goes, as Godot ran uncapped without vsync.
    /// </summary>
    private void ApplyVSync(bool enabled)
    {
        _vsync = enabled;
        PresentMode mode = enabled ? PresentMode.VSync
            : GraphicsDevice.SupportsPresentMode(MainWindow, PresentMode.Mailbox) ? PresentMode.Mailbox
            : PresentMode.Immediate;
        GraphicsDevice.SetSwapchainParameters(MainWindow, SwapchainComposition.SDR, mode);
        // MoonWorks' Uncapped mode draws without updating between timesteps, so
        // "off" is a cap no frame reaches: every frame still gets one update.
        SetFramePacingSettings(FramePacingSettings.CreateCapped(enabled ? RefreshRate() : _maxFps > 0 ? _maxFps : 100_000, 1));
        // Under KDE fullscreen the compositor scans our buffer out and holds it
        // until the next flip; with two frames in flight vsync locked at half
        // the refresh rate with the GPU idle. A third costs at most one refresh
        // of latency while vsync is on.
        GraphicsDevice.SetAllowedFramesInFlight(3);
    }

    /// <summary>What the terminal reads and sets; see <see cref="HostTerminal"/>.</summary>
    internal bool VSync
    {
        get => _vsync;
        set => ApplyVSync(value);
    }

    /// <summary>The frame cap while vsync is off; 0 for none.</summary>
    internal int MaxFps
    {
        get => _maxFps;
        set
        {
            _maxFps = Math.Max(0, value);
            ApplyVSync(_vsync);
        }
    }

    internal int DisplayHz => RefreshRate();

    internal double CurrentFps => Fps.GetFps();

    internal TerminalCommands Commands => Terminal;

    internal void SetWindowMode(WindowMode mode) => HostWindowMode.Apply(MainWindow.Handle, mode, _window.Width, _window.Height);

    internal void RequestScreenshot() => _screenshotRequested = true;

    private unsafe int RefreshRate()
    {
        SDL.SDL_DisplayMode* display = SDL.SDL_GetCurrentDisplayMode(SDL.SDL_GetDisplayForWindow(MainWindow.Handle));
        return display is null || display->refresh_rate < 1 ? 60 : (int)MathF.Round(display->refresh_rate);
    }

    protected override void Step() { }

    protected override void Update(TimeSpan step)
    {
        // Real time since the last update, as Godot's _Process had: a slow frame
        // drops the catch-up updates (one per tick), so the fixed step would undercount.
        float delta = _clock.Step();

        Xanadu.Core.Diagnostics.LaunchTrace.Ready();
        if (_drawnSinceUpdate)
            _autopsy?.BeginFrame();
        _drawnSinceUpdate = false;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        long lap = started;
        _probe?.BeginPhase();
        TextInput.Update(Inputs.Keyboard, delta);
        HostKeys.Poll(this, Inputs.Keyboard, TextInput.Claimed);
        Pointer.Follow(MainWindow, new Vector2(Width, Height));
        Pointer.Poll(MainWindow, Entities);
        _shaderInput.Poll();
        float time = _clock.Seconds;
        Xanadu.Core.Tweens.ClipClocks.SetSeconds(time);
        BeforeSystems(delta);
        _phases.Lap(HostFramePhases.Phase.Input, ref lap);
        if (_startupLines is { } lines && _ui?.Terminal is { } terminal)
        {
            _startupLines = null;
            foreach (string line in lines.Split(';'))
                terminal.Run(line);
            terminal.Show(true);
        }
        _ui?.Update(new UpdateTick(delta, time));
        _sessions.Update(new UpdateTick(delta, time));
        _phases.Lap(HostFramePhases.Phase.UiAndSystems, ref lap);
        Tick(delta, time);
        Pointer.EndFrame();
        _phases.Lap(HostFramePhases.Phase.ExeTick, ref lap);
        _phases.Add(HostFramePhases.Phase.Update, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        _probe?.EndUpdate();
        if (_autopsy is not null)
        {
            if (Systems is { } systems)
                _autopsy.SampleSystems(systems);
            _autopsy.AddUpdate(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    protected override void Draw(double alpha)
    {
        _probe?.BeginPhase();
        _drawStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _drawLap = _drawStarted;
        _acquireMs = 0;
        try
        {
            DrawFrame();
        }
        finally
        {
            _probe?.EndDraw();
            // Whatever followed the canvas: the blit, the submit, a shot.
            _phases.Lap(HostFramePhases.Phase.Submit, ref _drawLap);
            _phases.Add(HostFramePhases.Phase.Draw, System.Diagnostics.Stopwatch.GetElapsedTime(_drawStarted).TotalMilliseconds);
            _phases.EndFrame();
            _drawnSinceUpdate = true;
            _autopsy?.AddDraw(System.Diagnostics.Stopwatch.GetElapsedTime(_drawStarted).TotalMilliseconds, _acquireMs);
        }
    }

    private long _drawStarted;
    private long _drawLap;
    private double _acquireMs;
    private long _frameNumber;

    /// <summary>
    /// A <c>--shot</c> run keeps its window hidden: it never takes focus or the keyboard, and draws to <see cref="Target"/>
    /// alone (a hidden window's swapchain gives no texture). <c>XANADU_SHOW_SHOTS=1</c> shows it anyway.
    /// </summary>
    protected override bool ShowsWindow => _window.ShotPath is null || Environment.GetEnvironmentVariable("XANADU_SHOW_SHOTS") == "1";

    private void DrawFrame()
    {
        Fps.Frame();
        CommandBuffer commands = GraphicsDevice.AcquireCommandBuffer();
        _phases.Lap(HostFramePhases.Phase.AcquireCommands, ref _drawLap);
        long acquire = System.Diagnostics.Stopwatch.GetTimestamp();
        Texture? swapchain = commands.AcquireSwapchainTexture(MainWindow);
        _acquireMs = System.Diagnostics.Stopwatch.GetElapsedTime(acquire).TotalMilliseconds;
        _phases.Lap(HostFramePhases.Phase.WaitSwapchain, ref _drawLap);
        _probe?.EndAcquire();
        if (swapchain is null && ShowsWindow)
        {
            GraphicsDevice.Submit(commands);
            return;
        }

        GpuTimes.Poll();
        Text.Atlas.Flush();
        _phases.Lap(HostFramePhases.Phase.AtlasFlush, ref _drawLap);
        // "frame" closes before any submit below; GpuTimes counts frames by it.
        GpuScope frame = commands.Scope(GpuTimes.FrameName(_autopsy?.Number ?? _frameNumber++), whole: true);
        using (commands.Scope("offscreen"))
        {
            Tools.ShaderEditing.ShaderSessions.Render(Entities, commands);
            RenderOffscreen(commands);
        }
        _phases.Lap(HostFramePhases.Phase.Offscreen, ref _drawLap);

        Color background = UiThemes.Default.Backdrop;
        _animatedIcon?.BeforeRender(Seconds);
        using (commands.Scope("canvas"))
            Renderer.Render(commands, Target, new MwColor(background.R, background.G, background.B, 1f), Seconds, _phases);
        _animatedIcon?.AfterRender(commands);
        bool reads = Tools.ShaderEditing.ShaderSessions.Read(Entities, commands); // a preview's PNG, collected once the GPU is done
        _phases.Lap(HostFramePhases.Phase.Canvas, ref _drawLap);
        if (swapchain is not null)
            using (commands.Scope("blit to window"))
                commands.Blit(Target, swapchain, Filter.Linear);
        frame.Dispose();
        _frames++;
        if (_splash is not null) { _splash.Dispose(); _splash = null; }
        bool last = true;
        string? due = _screenshotRequested ? null : _requestedShot ?? _window.ShotDue(_frames, out last);
        if (_screenshotRequested || due is not null)
        {
            // Either shot submits the frame and waits for it, so what the tools read back is there too.
            SaveShot(commands, due, last);
            Tools.ShaderEditing.ShaderSessions.Collect(Entities, reads);
            return;
        }

        Fence submitted = GraphicsDevice.SubmitAndAcquireFence(commands);
        if (reads)
            GraphicsDevice.WaitForFence(submitted);
        Tools.ShaderEditing.ShaderSessions.Collect(Entities, reads);
        Renderer.Submitted(submitted);
        HostBurst.Run(GraphicsDevice, Renderer, Target, Seconds, BurstFrame);
    }

    /// <summary>After a frame is submitted: true asks for one more, drawn at once and never shown (<see cref="HostBurst"/>).</summary>
    protected virtual bool BurstFrame() => false;

    /// <summary>The <c>--shot</c> due at <paramref name="path"/> (quitting after the last), or with none, F12's.</summary>
    private void SaveShot(CommandBuffer commands, string? path, bool last)
    {
        _screenshotRequested = false;
        if (path is null)
        {
            Notify(Screenshot.SaveNamed(GraphicsDevice, commands, Target, ScreenshotName()));
            return;
        }

        GpuTimes.Poll(now: true);
        Console.WriteLine($"Canvas: {Canvas.Count} items, {Renderer.LastBatchCount} draw calls, " +
            $"{Renderer.LastOffscreenCount} offscreen passes, {Renderer.LastCopyCount} screen copies, " +
            $"{Renderer.LastPrimitiveCount} primitives placed, {Renderer.LastUploadCount} sent");
        Screenshot.Save(GraphicsDevice, commands, Target, Width, Height, path);
        if (_requestedShot is not null || last)
            Quit();
    }

    protected override void Destroy()
    {
        SaveAutopsy();
        if (Xanadu.Core.Diagnostics.LaunchTrace.Active)
            Autopsy.LaunchStore.Save(_launchApp);
        _sampler?.Stop();
        Shutdown();
        _animatedIcon?.Dispose();
        Tools.ShaderEditing.ShaderSessions.CloseAll(Entities);
        _splash?.Dispose();
        _ui?.Dispose();
        Text.Dispose();
        Renderer.Dispose();
        _gpuMemory.Dispose();
    }
}
