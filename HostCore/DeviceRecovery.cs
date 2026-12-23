using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Xanadu.Host;

/// <summary>A device-loss recovery handed to the restarted tool process through its environment.</summary>
internal sealed record DeviceRecoveryState(string Stack, long Frame, int Attempt, string Reason, string Notice, string Problem, bool HoldPaused);

/// <summary>
/// Lost-device recovery for the shader tool: a device loss can't be recovered inside a MoonWorks process
/// (<see cref="MoonWorks.Game"/> owns its device and every subsystem holds resources made on it), so the tool
/// saves what the CPU holds, starts a fresh copy of itself on the same stack and gets out of the way. The new
/// process waits for the old one's journal lock to go, restores the edits and says on the bar and in the
/// problems what was running when the device was lost. A plan that loses it again opens paused instead of
/// restarting forever.
/// </summary>
internal static class DeviceRecovery
{
    private const string StackVar = "XANADU_DEVICE_LOST_STACK";
    private const string FrameVar = "XANADU_DEVICE_LOST_FRAME";
    private const string AttemptVar = "XANADU_DEVICE_LOST_ATTEMPT";
    private const string ReasonVar = "XANADU_DEVICE_LOST_REASON";
    private const string ParentVar = "XANADU_DEVICE_LOST_PARENT";

    /// <summary>Restarts after this many startup losses (frame 0) without any world frame running stop the loop.</summary>
    private const int MaxStartupRestarts = 4;

    /// <summary>What the restarted process is to show on the bar; null in a tool that wasn't recovered.</summary>
    public static string? Notice { get; set; }

    /// <summary>What the restarted process lists in the problems; null in a tool that wasn't recovered.</summary>
    public static string? Problem { get; set; }

    /// <summary>Reads what a previous copy of the tool left in the environment; null when this launch is not a recovery.</summary>
    public static DeviceRecoveryState? Read()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(AttemptVar), NumberStyles.Integer, CultureInfo.InvariantCulture, out int attempt)
            || attempt < 1)
            return null;
        string stack = Environment.GetEnvironmentVariable(StackVar) ?? "";
        long.TryParse(Environment.GetEnvironmentVariable(FrameVar), NumberStyles.Integer, CultureInfo.InvariantCulture, out long frame);
        string reason = Environment.GetEnvironmentVariable(ReasonVar) ?? "device lost";
        bool hold = attempt >= 2;
        string where = stack.Length > 0 ? $"running {stack} at frame {frame}" : $"at frame {frame}";
        string notice = hold
            ? $"device lost again {where} · restarted paused"
            : $"device lost {where} · restarted";
        string problem = hold
            ? $"device was lost again while {where} ({reason}): the tool restarted and holds the world paused; fix the code, then press play"
            : $"device was lost while {where} ({reason}): the shader tool restarted and reopened the stack; unsaved edits were kept";
        return new DeviceRecoveryState(stack, frame, attempt, reason, notice, problem, hold);
    }

    /// <summary>
    /// Starts a fresh copy of this tool on the same stack and arguments, with the recovery variables set for it.
    /// <paramref name="args"/> are the tool's own command-line arguments, without the program name.
    /// </summary>
    public static bool Restart(string? stack, long frame, Exception error, string[] args)
    {
        DeviceRecoveryState? was = Read();
        int attempt = (was?.Attempt ?? 0) + 1;
        if (was is not null && frame == 0 && attempt > MaxStartupRestarts)
        {
            Console.Error.WriteLine($"Device loss repeated at startup ({attempt - 1} restarts); not restarting again.");
            return false;
        }
        string reason = DeviceLoss.Describe(error);
        Console.Error.WriteLine(stack is { Length: > 0 }
            ? $"Device lost while running {stack} at frame {frame}: {reason}; restarting the shader tool"
            : $"Device lost at frame {frame}: {reason}; restarting the shader tool");
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("No process path to restart the tool");
        var argv = new List<string> { exe };
        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase)
            && AssemblyEntry() is { } entry)
            argv.Add(entry);
        argv.AddRange(ChildArgs(args, stack));
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        var existing = Environment.GetEnvironmentVariables();
        foreach (string key in existing.Keys)
            env[key] = existing[key] as string;
        env[StackVar] = stack ?? "";
        env[FrameVar] = frame.ToString(CultureInfo.InvariantCulture);
        env[AttemptVar] = attempt.ToString(CultureInfo.InvariantCulture);
        env[ReasonVar] = reason;
        env[ParentVar] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        Console.Out.Flush();
        Console.Error.Flush();
        // On Unix the tool replaces itself (exec): the same process the caller started goes on with the fresh image,
        // its journal file descriptors closed on exec, and the same window/terminal waits for it.
        if (!OperatingSystem.IsWindows())
            Exec(exe, argv, env);
        var start = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            WorkingDirectory = Environment.CurrentDirectory,
        };
        for (int i = 1; i < argv.Count; i++)
            start.ArgumentList.Add(argv[i]);
        start.Environment[StackVar] = stack ?? "";
        start.Environment[FrameVar] = frame.ToString(CultureInfo.InvariantCulture);
        start.Environment[AttemptVar] = attempt.ToString(CultureInfo.InvariantCulture);
        start.Environment[ReasonVar] = reason;
        start.Environment[ParentVar] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        using Process? child = Process.Start(start);
        if (child is null)
        {
            Console.Error.WriteLine("Could not start the replacement shader tool.");
            return false;
        }
        ExitNow(0);
        return true;
    }

    [DllImport("libc", EntryPoint = "execve", SetLastError = true)]
    private static extern int Execve(IntPtr path, IntPtr[] argv, IntPtr[] envp);

    /// <summary>Replaces this process with <paramref name="path"/>; returns only when execve fails.</summary>
    private static void Exec(string path, List<string> argv, Dictionary<string, string?> env)
    {
        var allocated = new List<IntPtr>();
        try
        {
            IntPtr[] argp = Pointers(argv, allocated);
            var pairs = new List<string>();
            foreach ((string key, string? value) in env)
                if (value is not null)
                    pairs.Add($"{key}={value}");
            IntPtr[] envp = Pointers(pairs, allocated);
            IntPtr pathPtr = Marshal.StringToCoTaskMemUTF8(path);
            allocated.Add(pathPtr);
            Execve(pathPtr, argp, envp);
            Console.Error.WriteLine($"Could not replace the process (execve error {Marshal.GetLastPInvokeError()}); starting it instead.");
        }
        finally
        {
            foreach (IntPtr pointer in allocated)
                Marshal.FreeCoTaskMem(pointer);
        }
    }

    private static IntPtr[] Pointers(List<string> values, List<IntPtr> allocated)
    {
        var pointers = new IntPtr[values.Count + 1];
        for (int i = 0; i < values.Count; i++)
        {
            IntPtr pointer = Marshal.StringToCoTaskMemUTF8(values[i]);
            allocated.Add(pointer);
            pointers[i] = pointer;
        }
        return pointers;
    }

    /// <summary>The old process's arguments with <c>--open=</c> pointing at the stack that was running.</summary>
    private static List<string> ChildArgs(string[] args, string? stack)
    {
        var result = new List<string>();
        bool opened = false;
        foreach (string arg in args)
        {
            if (arg.StartsWith("--open=", StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(stack))
                {
                    opened = true;
                    result.Add(arg);
                }
                else if (!opened)
                {
                    opened = true;
                    result.Add("--open=" + stack);
                }
                continue;
            }
            result.Add(arg);
        }
        if (!opened && !string.IsNullOrEmpty(stack))
            result.Add("--open=" + stack);
        return result;
    }

    private static string? AssemblyEntry() => System.Reflection.Assembly.GetEntryAssembly()?.Location is { Length: > 0 } location ? location : null;

    /// <summary>The arguments this process was started with, past the program path.</summary>
    public static string[] OwnArgs()
    {
        string[] all = Environment.GetCommandLineArgs();
        return all.Length > 1 ? all[1..] : [];
    }

    /// <summary>Waits for the process that restarted this one to end, so its journal folder lock is gone before the journal is read.</summary>
    public static void WaitForParent()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(ParentVar), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)
            || pid <= 0 || pid == Environment.ProcessId)
            return;
        long deadline = Environment.TickCount64 + 5000;
        while (Environment.TickCount64 < deadline)
        {
            try
            {
                using Process parent = Process.GetProcessById(pid);
                if (parent.HasExited)
                    break;
            }
            catch (ArgumentException)
            {
                break;
            }
            catch (InvalidOperationException)
            {
                break;
            }
            Thread.Sleep(10);
        }
        Environment.SetEnvironmentVariable(ParentVar, null);
    }

    [DllImport("libc", EntryPoint = "_exit")]
    private static extern void UnixExit(int status);

    /// <summary>Ends this process at once: no GPU teardown on a lost device, no waiting on the replacement.</summary>
    internal static void ExitNow(int status)
    {
        if (OperatingSystem.IsWindows())
            Environment.Exit(status);
        else
            UnixExit(status);
    }
}
