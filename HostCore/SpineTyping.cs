using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Host;

/// <summary>
/// Typed characters and the clipboard for a world that uses <c>engine.typing</c>. Typing is on only while the world asks for
/// it, so an input method doesn't take a game's keys. A paste is sent as typed characters: it is part of the frame's input,
/// so a tape replays it without the clipboard.
/// </summary>
internal sealed class SpineTyping
{
    /// <summary>The most characters a frame sends: the inbox's size.</summary>
    internal const int Most = 256;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Request(uint Active, uint Pastes, uint Copies, uint CopiedCount);

    private static readonly OutboxId<Request> RequestOutbox = new("typingRequest");
    private static readonly OutboxId<uint> CopiedOutbox = new("copiedText");

    private Request? _done;
    private bool _active;

    /// <summary>
    /// Carries out the world's requests and returns the characters typed since the last call, as code points.
    /// <paramref name="keys"/> is whether the world has the keyboard.
    /// </summary>
    public uint[] Take(IGpuBridge bridge, bool keys)
    {
        ReadOnlySpan<Request> requests = bridge.ReadOutbox(RequestOutbox);
        ReadOnlySpan<uint> copied = bridge.ReadOutbox(CopiedOutbox);
        ITextEntry entry = HostPlatform.TextEntry;
        Request request = requests.IsEmpty ? default : requests[0];

        bool active = keys && request.Active != 0;
        string typed = _active ? entry.TakeTyped() : "";
        if (active != _active)
            entry.Claimed = _active = active;

        // The first request read, and one from before a rewind, only set the counts.
        if (keys && _done is { } done && request.Copies == done.Copies + 1)
            entry.Clipboard = string.Concat(copied[..(int)Math.Min(request.CopiedCount, (uint)copied.Length)].ToArray()
                .Where(Rune.IsValid).Select(point => new Rune(point).ToString()));
        if (active && _done is { } before && request.Pastes == before.Pastes + 1)
            typed += entry.Clipboard.ReplaceLineEndings(" ");
        _done = requests.IsEmpty ? null : request;
        return [.. typed.EnumerateRunes().Take(Most).Select(rune => (uint)rune.Value)];
    }

    /// <summary>Turns typing off when the world stops being shown.</summary>
    public void Stop()
    {
        if (_active)
            HostPlatform.TextEntry.Claimed = _active = false;
        _done = null;
    }
}
