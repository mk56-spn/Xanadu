using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Xanadu.Slang;

/// <summary>
/// Slang's C API, called directly: target code for a command line, and a module container
/// for one (which Slangc.NET doesn't carry). The native library is the one Slangc.NET's
/// package ships.
/// </summary>
/// <remarks>
/// Sessions are made on first use and kept, a few at most (<see cref="MostSessions"/>). Making one
/// takes about 200 ms and 200 MB (it reads Slang's whole core module), and Slang gives none of that
/// back when a session is destroyed, so one is made only when every other is busy: a session isn't
/// safe to use from two threads, so each call borrows one for itself. Compiles from one thread at a
/// time (the editor's) keep one session; compiles side by side (the tests) get up to
/// <see cref="MostSessions"/>. A launch that finds everything in the shader cache never makes one.
/// </remarks>
internal static class SlangNative
{
    private const string Library = "slang-compiler";
    private const int ModuleContainer = 1;

    [DllImport(Library)] private static extern IntPtr spCreateSession(IntPtr unused);
    [DllImport(Library)] private static extern IntPtr spCreateCompileRequest(IntPtr session);
    [DllImport(Library)] private static extern void spDestroyCompileRequest(IntPtr request);
    [DllImport(Library)] private static extern int spProcessCommandLineArguments(IntPtr request, IntPtr[] args, int count);
    [DllImport(Library)] private static extern void spSetOutputContainerFormat(IntPtr request, int format);
    [DllImport(Library)] private static extern void spSetTargetFlags(IntPtr request, int targetIndex, uint flags);
    [DllImport(Library)] private static extern int spCompile(IntPtr request);
    [DllImport(Library)] private static extern IntPtr spGetDiagnosticOutput(IntPtr request);
    [DllImport(Library)] private static extern IntPtr spGetCompileRequestCode(IntPtr request, out UIntPtr size);
    [DllImport(Library)] private static extern IntPtr spGetEntryPointCode(IntPtr request, int entryPointIndex, out UIntPtr size);
    [DllImport(Library)] private static extern int spGetContainerCode(IntPtr request, out IntPtr blob);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint Release(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr BufferPointer(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate UIntPtr BufferSize(IntPtr self);

    /// <summary>
    /// The most sessions ever made: compiles past this many at once wait for one. 4 unless the process sets
    /// <c>XANADU_SLANG_SESSIONS</c> before its first compile (the test suites take more).
    /// </summary>
    public static int MostSessions { get; } =
        int.TryParse(Environment.GetEnvironmentVariable("XANADU_SLANG_SESSIONS"), out int asked) && asked > 0 ? asked : 4;

    private static readonly System.Threading.SemaphoreSlim Free = new(MostSessions, MostSessions);
    private static readonly Stack<IntPtr> Idle = [];

    static SlangNative() => NativeLibrary.SetDllImportResolver(typeof(SlangNative).Assembly, Resolve);

    /// <summary>Slang's own native library, from where Slangc.NET's package puts it.</summary>
    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? paths)
    {
        if (name != Library)
            return IntPtr.Zero;
        string file = OperatingSystem.IsWindows() ? "slang-compiler.dll"
            : OperatingSystem.IsMacOS() ? "libslang-compiler.dylib" : "libslang-compiler.so";
        foreach (string folder in Folders())
        {
            if (NativeLibrary.TryLoad(Path.Combine(folder, file), out IntPtr handle))
                return handle;
        }

        return IntPtr.Zero;
    }

    /// <summary>Where Slangc.NET's package puts Slang's native libraries, most likely first.</summary>
    public static IEnumerable<string> Folders()
    {
        string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        string arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        yield return Path.Combine(AppContext.BaseDirectory, "runtimes", $"{os}-{arch}", "native");
        yield return AppContext.BaseDirectory;
    }

    /// <summary>Makes the session now if it isn't there, so the first compile doesn't wait for it.</summary>
    public static void Warm() => Give(Borrow());

    /// <summary>A session for this call alone: an idle one, or a new one while fewer than <see cref="MostSessions"/> exist.</summary>
    private static IntPtr Borrow()
    {
        Free.Wait();
        lock (Idle)
            if (Idle.TryPop(out IntPtr idle))
                return idle;
        using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span("slang: new session");
        return spCreateSession(IntPtr.Zero);
    }

    /// <summary>What a compile is, for the launch breakdown: its file's stem, stages and entries.</summary>
    private static string Describe(string what, IReadOnlyList<string> args)
    {
        var entries = new List<string>();
        string stage = "";
        for (int i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == "-entry")
                entries.Add(args[i + 1]);
            else if (args[i] == "-stage")
                stage = args[i + 1];
        }
        string shown = entries.Count <= 3 ? string.Join(" ", entries) : $"{entries[0]} … ×{entries.Count}";
        return $"slang {what}: {stage} {shown} ({Path.GetFileName(args.Count > 0 ? args[0] : "")})";
    }

    private static void Give(IntPtr session)
    {
        lock (Idle)
            Idle.Push(session);
        Free.Release();
    }

    /// <summary>The target code a <c>slangc</c> command line gives; throws with Slang's diagnostics when it refuses.</summary>
    public static byte[] Compile(IReadOnlyList<string> args)
    {
        IntPtr session = Borrow();
        try
        {
            IntPtr request = spCreateCompileRequest(session);
            IntPtr[] strings = [.. args.Select(Marshal.StringToCoTaskMemUTF8)];
            try
            {
                using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span(Describe("compile", args));
                int result = spProcessCommandLineArguments(request, strings, strings.Length);
                if (result >= 0)
                    result = spCompile(request);
                if (result < 0)
                    // A plain Exception, as Slangc.NET threw: its message is what callers read.
                    throw new Exception(Diagnostics(request) is { Length: > 0 } said ? said : "Slang refused it");

                IntPtr code = spGetCompileRequestCode(request, out UIntPtr size);
                byte[] bytes = new byte[checked((int)size.ToUInt64())];
                if (bytes.Length > 0)
                    Marshal.Copy(code, bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                foreach (IntPtr text in strings)
                    Marshal.FreeCoTaskMem(text);
                spDestroyCompileRequest(request);
            }
        }
        finally
        {
            Give(session);
        }
    }

    /// <summary>The target code for each <c>-entry</c> on a <c>slangc</c> command line, in order; throws with Slang's diagnostics when it refuses.</summary>
    public static byte[][] CompileEntries(IReadOnlyList<string> args, int entryCount)
    {
        IntPtr session = Borrow();
        try
        {
            IntPtr request = spCreateCompileRequest(session);
            IntPtr[] strings = [.. args.Select(Marshal.StringToCoTaskMemUTF8)];
            try
            {
                int result = spProcessCommandLineArguments(request, strings, strings.Length);
                if (result >= 0)
                {
                    // Keep GENERATE_SPIRV_DIRECTLY (1 << 10) while clearing GENERATE_WHOLE_PROGRAM (1 << 8)
                    // so spGetEntryPointCode returns standalone SPIR-V per entry point.
                    spSetTargetFlags(request, 0, 1u << 10);
                    using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span(Describe("batch", args));
                    result = spCompile(request);
                }
                if (result < 0)
                    throw new Exception(Diagnostics(request) is { Length: > 0 } said ? said : "Slang refused it");

                var outputs = new byte[entryCount][];
                for (int i = 0; i < entryCount; i++)
                {
                    IntPtr code = spGetEntryPointCode(request, i, out UIntPtr size);
                    int length = checked((int)size.ToUInt64());
                    if (code == IntPtr.Zero || length == 0)
                        throw new Exception(Diagnostics(request) is { Length: > 0 } said ? said : $"Slang gave no code for entry {i}");
                    byte[] bytes = new byte[length];
                    Marshal.Copy(code, bytes, 0, length);
                    outputs[i] = bytes;
                }
                return outputs;
            }
            finally
            {
                foreach (IntPtr text in strings)
                    Marshal.FreeCoTaskMem(text);
                spDestroyCompileRequest(request);
            }
        }
        finally
        {
            Give(session);
        }
    }

    /// <summary>One module's container (a <c>.slang-module</c>'s bytes), or null with Slang's diagnostics.</summary>
    public static byte[]? BuildModule(IReadOnlyList<string> args, out string diagnostics)
    {
        IntPtr session = Borrow();
        try
        {
            IntPtr request = spCreateCompileRequest(session);
            IntPtr[] strings = [.. args.Select(Marshal.StringToCoTaskMemUTF8)];
            try
            {
                int result = spProcessCommandLineArguments(request, strings, strings.Length);
                if (result >= 0)
                {
                    spSetOutputContainerFormat(request, ModuleContainer);
                    using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span($"slang module: {Path.GetFileName(args[0])}");
                    result = spCompile(request);
                }

                diagnostics = Diagnostics(request);
                if (result < 0 || spGetContainerCode(request, out IntPtr blob) < 0 || blob == IntPtr.Zero)
                    return null;
                return Read(blob);
            }
            finally
            {
                foreach (IntPtr text in strings)
                    Marshal.FreeCoTaskMem(text);
                spDestroyCompileRequest(request);
            }
        }
        finally
        {
            Give(session);
        }
    }

    private static string Diagnostics(IntPtr request) => Marshal.PtrToStringUTF8(spGetDiagnosticOutput(request)) ?? "";

    /// <summary>An ISlangBlob's bytes, then the blob released (its vtable: query, add, release, pointer, size).</summary>
    private static byte[] Read(IntPtr blob)
    {
        IntPtr table = Marshal.ReadIntPtr(blob);
        IntPtr Slot(int index) => Marshal.ReadIntPtr(table, index * IntPtr.Size);
        try
        {
            IntPtr data = Marshal.GetDelegateForFunctionPointer<BufferPointer>(Slot(3))(blob);
            int size = checked((int)Marshal.GetDelegateForFunctionPointer<BufferSize>(Slot(4))(blob).ToUInt64());
            byte[] bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, size);
            return bytes;
        }
        finally
        {
            Marshal.GetDelegateForFunctionPointer<Release>(Slot(2))(blob);
        }
    }
}
