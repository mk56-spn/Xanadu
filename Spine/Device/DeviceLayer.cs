using System.IO;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine.Device;

/// <summary>
/// The Vulkan SDL_GPU leaves out, from our layer under it (HostCore/Native/device_layer.c):
/// the API version raised to 1.4, every device feature switched on (64-bit ints and atomics,
/// float atomics, shader clock, mesh shaders, device-generated commands…), storage buffers with
/// GPU addresses, and the barriers SDL can't know a pointer needs. Always on where it's built
/// (Linux, with External/fetch-vulkan-headers.sh); <c>XANADU_DEVICE_LAYER=0</c> leaves it out,
/// <c>=1</c> prints what the device was made with.
/// </summary>
public static unsafe class DeviceLayer
{
    private const string LayerName = "VK_LAYER_XANADU_device";
    private const string LayerFile = "libxanadu_device.so";
    private const string Command = "xdv:";

    private static delegate* unmanaged<nint, ulong> _address;
    private static delegate* unmanaged<byte*> _report;
    private static delegate* unmanaged<byte*, int> _driver;
    private static delegate* unmanaged<int> _active;
    private static delegate* unmanaged<int> _addresses;
    private static delegate* unmanaged<nint, ulong> _pipeline;
    private static delegate* unmanaged<int> _generated;
    private static delegate* unmanaged<nint, ulong> _graphicsPipeline;
    private static delegate* unmanaged<byte*, int> _drawMake;
    private static delegate* unmanaged<int> _generatedGraphics;
    private static delegate* unmanaged<int> _bindless;
    private static delegate* unmanaged<nint, uint> _bindlessSampled;
    private static delegate* unmanaged<nint, uint> _bindlessStorage;
    private static delegate* unmanaged<nint, uint> _bindlessSampledArray;
    private static delegate* unmanaged<byte*, void> _naming;
    private static delegate* unmanaged<byte*, void> _cacheFile;
    private static delegate* unmanaged<byte*, int, int> _readStats;
    private static delegate* unmanaged<void> _farmStart, _wake;
    private static bool _print;

    private static bool _seen;

    /// <summary>True once the layer is in the chain and saw the device made (asked of it until then; it stays so).</summary>
    public static bool Active => _seen || (_seen = _active != null && _active() != 0);

    /// <summary>What the device was made with, one line each ("" without the layer).</summary>
    public static string Report => _report == null ? "" : Marshal.PtrToStringUTF8((nint)_report()) ?? "";

    /// <summary>Puts the layer in Vulkan's chain. Must run before the graphics device is made.</summary>
    public static void Install()
    {
        string? setting = Environment.GetEnvironmentVariable("XANADU_DEVICE_LAYER");
        if (setting == "0" || !OperatingSystem.IsLinux())
            return;
        _print = setting == "1";

        string folder = AppContext.BaseDirectory.TrimEnd('/');
        string library = Path.Combine(folder, LayerFile);
        if (!File.Exists(library))
        {
            Console.WriteLine($"Device layer: {LayerFile} isn't built; run External/fetch-vulkan-headers.sh and rebuild");
            return;
        }

        VulkanLayerChain.Add(LayerName, folder);

        // The loader opens the same file, so this handle reaches the layer's own tables.
        nint handle = NativeLibrary.Load(library);
        _address = (delegate* unmanaged<nint, ulong>)NativeLibrary.GetExport(handle, "xdv_address");
        _report = (delegate* unmanaged<byte*>)NativeLibrary.GetExport(handle, "xdv_report");
        _driver = (delegate* unmanaged<byte*, int>)NativeLibrary.GetExport(handle, "xdv_driver");
        _active = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "xdv_active");
        _addresses = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "xdv_addresses");
        _pipeline = (delegate* unmanaged<nint, ulong>)NativeLibrary.GetExport(handle, "xdv_pipeline");
        _generated = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "xdv_generated");
        _graphicsPipeline = (delegate* unmanaged<nint, ulong>)NativeLibrary.GetExport(handle, "xdv_graphics_pipeline");
        _drawMake = (delegate* unmanaged<byte*, int>)NativeLibrary.GetExport(handle, "xdv_draw_make");
        _generatedGraphics = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "xdv_generated_graphics");
        _bindless = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "xdv_bindless");
        _bindlessSampled = (delegate* unmanaged<nint, uint>)NativeLibrary.GetExport(handle, "xdv_bindless_sampled");
        _bindlessStorage = (delegate* unmanaged<nint, uint>)NativeLibrary.GetExport(handle, "xdv_bindless_storage");
        if (NativeLibrary.TryGetExport(handle, "xdv_bindless_sampled_array", out nint sampledArray))
            _bindlessSampledArray = (delegate* unmanaged<nint, uint>)sampledArray;
        _cacheFile = (delegate* unmanaged<byte*, void>)NativeLibrary.GetExport(handle, "xdv_cache_file");
        _farmStart = (delegate* unmanaged<void>)NativeLibrary.GetExport(handle, "xdv_farm_start");
        _wake = (delegate* unmanaged<void>)NativeLibrary.GetExport(handle, "xdv_wake");
        ((delegate* unmanaged<int, void>)NativeLibrary.GetExport(handle, "xdv_farm"))(FarmWorkers);
        string? stats = Environment.GetEnvironmentVariable("XANADU_GPU_STATS");
        if (stats is "1" or "ide")
        {
            _naming = (delegate* unmanaged<byte*, void>)NativeLibrary.GetExport(handle, "xdv_naming");
            _readStats = (delegate* unmanaged<byte*, int, int>)NativeLibrary.GetExport(handle, "xdv_read_stats");
        }
    }

    /// <summary>
    /// How many pipelines are built at once, each in a process of its own (HostCore/Native/pipeline_farm.h): the driver
    /// builds two or three at a time in one. <c>XANADU_PIPELINE_WORKERS</c> sets another number, 0 for none.
    /// </summary>
    public static int FarmWorkers { get; } =
        int.TryParse(Environment.GetEnvironmentVariable("XANADU_PIPELINE_WORKERS"), out int asked) ? Math.Max(0, asked) : Math.Max(2, Environment.ProcessorCount / 2);

    /// <summary>Starts the farm's workers ahead of the first pipeline that wants one: they take a third of a second to be ready.</summary>
    public static void StartFarm()
    {
        if (_farmStart != null)
            _farmStart();
    }

    /// <summary>Opens a device in a process of its own and closes it, which has the driver raise a lowered clock (<see cref="GpuWake"/>). Takes a quarter of a second.</summary>
    internal static void Wake()
    {
        if (_wake != null)
            _wake();
    }

    /// <summary>True when the layer can keep pipelines on disk for us (<see cref="CacheNext"/>).</summary>
    public static bool CachesPipelines => _cacheFile != null;

    /// <summary>Whether a pipeline kept in <paramref name="file"/> is one this device's driver made, by its header; true before there is a device to ask.</summary>
    public static bool Made(string file)
    {
        const int before = 8, named = 24; // The header's size and version come first.
        Span<byte> header = stackalloc byte[before + named], driver = stackalloc byte[named];
        fixed (byte* d = driver)
            if (_driver == null || _driver(d) == 0)
                return true;
        using FileStream kept = File.OpenRead(file);
        return kept.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length && header[before..].SequenceEqual(driver);
    }

    /// <summary>
    /// Names the file the pipeline this thread creates next is cached in: the layer builds it through a pipeline cache
    /// loaded from there and writes it back. Null names none.
    /// </summary>
    public static void CacheNext(string? path)
    {
        if (_cacheFile == null)
            return;
        fixed (byte* bytes = System.Text.Encoding.UTF8.GetBytes((path ?? "") + "\0"))
            _cacheFile(bytes);
    }

    /// <summary>One compiled pipeline stage's driver statistics (registers, local/shared memory, binary size).</summary>
    public readonly record struct PipelineStageStat(string Pipeline, string Stage, (string Name, string Value)[] Metrics);

    /// <summary>What <see cref="ReadStats"/> drains into: it is asked every frame, and mostly finds nothing.</summary>
    private static readonly byte[] StatsBuffer = new byte[64 * 1024];

    /// <summary>Drains pipeline statistics captured since the last call (when <c>XANADU_GPU_STATS</c> is <c>1</c> or <c>ide</c>).</summary>
    public static System.Collections.Generic.IReadOnlyList<PipelineStageStat> ReadStats()
    {
        if (_readStats == null)
            return [];
        byte[] buf = StatsBuffer;
        int n;
        fixed (byte* ptr = buf)
            n = _readStats(ptr, buf.Length);
        if (n <= 0)
            return [];
        var result = new System.Collections.Generic.List<PipelineStageStat>();
        string text = System.Text.Encoding.UTF8.GetString(buf, 0, n);
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('\t');
            if (parts.Length < 2)
                continue;
            var metrics = new (string Name, string Value)[parts.Length - 2];
            for (int i = 2; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                metrics[i - 2] = eq > 0 ? (parts[i][..eq], parts[i][(eq + 1)..]) : (parts[i], "");
            }
            result.Add(new PipelineStageStat(parts[0], parts[1], metrics));
        }
        return result;
    }

    /// <summary>
    /// Names the pipeline this thread creates next, for the statistics the layer prints about it
    /// (<c>XANADU_GPU_STATS=1</c>: registers, binary size, local memory). Nothing otherwise.
    /// </summary>
    public static void Naming(string name)
    {
        if (_naming == null)
            return;
        fixed (byte* bytes = System.Text.Encoding.UTF8.GetBytes(name + "\0"))
            _naming(bytes);
    }

    /// <summary>True once the device is made with buffer addresses: stacks then reach their lists by pointer.</summary>
    public static bool Addresses => Active && _addresses() != 0;

    /// <summary>
    /// Once the device is made: stops unless buffers have addresses, since every stack reaches its lists by pointer
    /// (<see cref="ListReach"/>) and binds none; then the report prints when asked for (<c>XANADU_DEVICE_LAYER=1</c>).
    /// </summary>
    public static void Announce()
    {
        if (!Addresses)
            throw new InvalidOperationException(Active
                ? "The device layer is loaded but buffers have no addresses: this GPU or driver lacks bufferDeviceAddress (Vulkan 1.2), which every stack needs."
                : "The device layer isn't in the device chain: every stack reaches its lists through it. Check External/fetch-vulkan-headers.sh ran and the layer built.");
        if (!_print)
            return;
        Console.WriteLine(Active ? "Device layer:\n  " + Report.TrimEnd().Replace("\n", "\n  ") : "Device layer: not in the device chain");
    }

    /// <summary>
    /// A storage buffer's GPU address, for a shader to reach it through a pointer. Ask each
    /// frame: SDL swaps the buffer underneath when it cycles or defragments. Throws without the
    /// layer, or for a buffer made without storage usage.
    /// </summary>
    public static ulong Address(Buffer buffer) => Address(buffer.Handle);

    /// <summary>A transfer buffer's GPU address, for a shader to read the bytes the CPU mapped in (cycling moves it).</summary>
    public static ulong Address(TransferBuffer buffer) => Address(buffer.Handle);

    private static ulong Address(nint handle)
    {
        if (!Active)
            throw new InvalidOperationException("Buffer addresses need the device layer (HostCore/Native/device_layer.c); it isn't in the device chain.");
        ulong address = _address(handle);
        return address != 0 ? address
            : throw new InvalidOperationException("The device layer has no address for this buffer: is it a storage or transfer buffer, and is SDL still 3.2?");
    }

    /// <summary>True once the device can run compute passes the GPU picks and sizes (<see cref="Generate"/>).</summary>
    public static bool Generated => Active && _generated() != 0;

    /// <summary>The Vulkan pipeline under an SDL compute pipeline, as <see cref="Generate"/> names it.</summary>
    public static ulong Pipeline(ComputePipeline pipeline)
    {
        ulong found = Generated ? _pipeline(pipeline.Handle) : 0;
        return found != 0 ? found
            : throw new InvalidOperationException("The device layer has no Vulkan pipeline for this compute pipeline: are generated commands on, and is SDL still 3.2?");
    }

    /// <summary>
    /// Runs up to <paramref name="most"/> sequences the GPU wrote at <paramref name="sequences"/>, each
    /// <c>{ uint pipeline; uint x, y, z; }</c>: an index into <paramref name="pipelines"/> and the workgroups to dispatch it
    /// with. <paramref name="count"/> is the address of how many there are (0 runs <paramref name="most"/>). Call it inside
    /// <paramref name="compute"/>, with the first pipeline and the resources the whole set reads bound: every pipeline
    /// runs on those, so all of them must share one layout. The buffer at <paramref name="sequences"/> needs indirect usage.
    /// </summary>
    public static void Generate(CommandBuffer commands, ComputePass compute, ReadOnlySpan<ulong> pipelines, ulong sequences, ulong count, uint most)
    {
        if (!Generated)
            throw new InvalidOperationException("Generated commands need the device layer with VK_EXT_device_generated_commands.");
        // SDL binds a pass's descriptors when it dispatches: an empty dispatch puts them in place for the set.
        compute.Dispatch(0, 0, 0);
        var label = new System.Text.StringBuilder($"{Command}generate {most} 0x{sequences:x} 0x{count:x}");
        foreach (ulong pipeline in pipelines)
            label.Append($" 0x{pipeline:x}");
        Send(commands, label.ToString());
    }

    /// <summary>True once the device can run graphics/mesh draws the GPU picks and sizes (<see cref="GenerateDraw"/>).</summary>
    public static bool GeneratedGraphics => Active && _generatedGraphics != null && _generatedGraphics() != 0;

    /// <summary>True once the global bindless descriptor set (set 4) is active.</summary>
    public static bool Bindless => Active && _bindless != null && _bindless() != 0;

    /// <summary>Registers <paramref name="texture"/> in the global bindless sampled-image table (set 4, binding 0). Returns 1..4095, or 0.</summary>
    public static uint BindlessSampled(Texture texture) =>
        Bindless && texture.Handle != 0 ? _bindlessSampled(texture.Handle) : 0;

    /// <summary>Registers <paramref name="texture"/> in the global bindless storage-image table (set 4, binding 2). Returns 1..4095, or 0.</summary>
    public static uint BindlessStorage(Texture texture) =>
        Bindless && texture.Handle != 0 ? _bindlessStorage(texture.Handle) : 0;

    /// <summary>Registers a layered <paramref name="texture"/> in the global bindless sampled 2D-array table (set 4, binding 3). Returns 1..4095, or 0.</summary>
    public static uint BindlessSampledArray(Texture texture) =>
        Bindless && _bindlessSampledArray != null && texture.Handle != 0 ? _bindlessSampledArray(texture.Handle) : 0;

    /// <summary>Transitions <paramref name="texture"/> to the Vulkan layout required for bindless sampled (false) or storage (true) access if needed.</summary>
    public static void BindlessReady(CommandBuffer commands, Texture texture, bool storage = false)
    {
        if (Bindless && texture.Handle != 0)
            Send(commands, $"{Command}bindless_ready {(ulong)texture.Handle:x} {(storage ? 1 : 0)}");
    }

    /// <summary>The Vulkan pipeline under an SDL graphics pipeline, as <see cref="GenerateDraw"/> names it.</summary>
    public static ulong Pipeline(GraphicsPipeline pipeline)
    {
        ulong found = GeneratedGraphics ? _graphicsPipeline(pipeline.Handle) : 0;
        return found != 0 ? found
            : throw new InvalidOperationException("The device layer has no Vulkan pipeline for this graphics pipeline: are generated graphics commands on?");
    }

    /// <summary>Pipelines one execution set holds: the native layer's <c>SET_MOST</c>.</summary>
    private const int MostPipelines = 256;

    /// <summary>
    /// The command that runs up to <paramref name="most"/> GPU-generated draw sequences at <paramref name="sequences"/>
    /// (how many at <paramref name="count"/>) over <paramref name="pipelines"/>, for <see cref="GenerateDraw"/>. The
    /// same for as long as its pipelines and buffers live: make it once, not a frame.
    /// </summary>
    public static string DrawCommand(ReadOnlySpan<ulong> pipelines, ulong sequences, ulong count, uint most, bool mesh)
    {
        if (!GeneratedGraphics)
            throw new InvalidOperationException("Generated graphics commands need the device layer with VK_EXT_device_generated_commands.");
        if (pipelines.Length > MostPipelines)
            throw new InvalidOperationException($"{pipelines.Length} pipelines in one generated draw; an execution set holds {MostPipelines}");
        var words = new System.Text.StringBuilder($"{(mesh ? 1 : 0)} {most} 0x{sequences:x} 0x{count:x}");
        foreach (ulong pipeline in pipelines)
            words.Append($" 0x{pipeline:x}");
        int id;
        fixed (byte* bytes = System.Text.Encoding.UTF8.GetBytes(words + "\0"))
            id = _drawMake(bytes);
        return id >= 0 ? $"{Command}draw {id}"
            : throw new InvalidOperationException($"The device layer refused the generated draw {words}");
    }

    /// <summary>Runs a <see cref="DrawCommand"/> inside an active <paramref name="pass"/>.</summary>
    public static void GenerateDraw(CommandBuffer commands, RenderPass pass, string drawCommand)
    {
        // Flush SDL's bound descriptors before executing generated commands.
        pass.DrawPrimitives(0, 0, 0, 0);
        commands.InsertDebugLabel(drawCommand);
    }

    /// <summary>A memory barrier recorded into <paramref name="commands"/> (outside a render pass), ordering pointer writes before what follows.</summary>
    public static void Barrier(CommandBuffer commands) => Send(commands, BarrierCommand);

    /// <summary>A lighter <see cref="Barrier"/> for between dispatches: only compute ran since the last full one.</summary>
    public static void ComputeBarrier(CommandBuffer commands) => Send(commands, ComputeBarrierCommand);

    private const string BarrierCommand = Command + "barrier", ComputeBarrierCommand = Command + "barrier compute", SyncOn = Command + "sync on", SyncOff = Command + "sync off";

    /// <summary>
    /// Turns the barrier the layer puts before every dispatch, render pass and copy (once any
    /// address is handed out) off or back on, from this point in recording.
    /// </summary>
    public static void AutoSync(CommandBuffer commands, bool on) => Send(commands, on ? SyncOn : SyncOff);

    /// <summary>Hands the layer <paramref name="command"/>, prefixed already (<see cref="Command"/>).</summary>
    private static void Send(CommandBuffer commands, string command)
    {
        if (Active)
            commands.InsertDebugLabel(command);
    }
}
