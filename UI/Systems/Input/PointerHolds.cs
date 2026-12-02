using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Xanadu.Ui.Systems.Input;

/// <summary>
/// What running stacks ask of the mouse: each <c>[Reported] Stored&lt;PointerHold&gt;</c> (<c>ui.input</c>) read back is
/// handed here by its type, and the host asks <see cref="Wanted"/> once an update. An ask nobody repeats for
/// <see cref="Fresh"/> (its stack closed or stopped) lapses, so a hold never outlives what asked for it.
/// </summary>
public static class PointerHolds
{
    /// <summary>The Slang type a stack declares its ask as.</summary>
    public const string Type = "PointerHold";

    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(0.25);

    private static Hold _hold;
    private static long _at;

    /// <summary>A stack's hold, read back from the GPU.</summary>
    public static void Report(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < Marshal.SizeOf<Hold>())
            return;
        Hold hold = MemoryMarshal.Read<Hold>(bytes);
        // Of several stacks the one holding wins.
        if (hold.Held == 0 && _hold.Held != 0 && Stopwatch.GetElapsedTime(_at) < Fresh)
            return;
        _hold = hold;
        _at = Stopwatch.GetTimestamp();
    }

    /// <summary>Whether a stack holds the mouse now, and how many times it has taken it.</summary>
    public static (bool Held, uint Takes) Wanted() =>
        _at != 0 && Stopwatch.GetElapsedTime(_at) < Fresh ? (_hold.Held != 0, _hold.Takes) : (false, _hold.Takes);

    [StructLayout(LayoutKind.Sequential)]
    private struct Hold
    {
        public uint Held;
        public uint Takes;
    }
}
