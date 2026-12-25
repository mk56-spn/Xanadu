using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.Rendering;

namespace Xanadu.Host;

/// <summary>
/// The pictures asked of the frame being drawn: F12's, the control socket's (<see cref="Control.HostControl"/>), and the
/// <c>--shot</c> ones, after the last of which the exe quits.
/// </summary>
internal sealed class HostShots(HostApp host, GraphicsDevice device, Texture target, HostWindowOptions window)
{
    private readonly Queue<(string Path, Rect2? Part, Action<string?> Saved)> _asked = [];
    private bool _named;
    private string? _last;

    /// <summary>The next frame, into <c>user://screenshots</c> (F12).</summary>
    public void Ask() => _named = true;

    /// <summary>The next frame to <paramref name="path"/>, then the exe quits.</summary>
    public void AskLast(string path) => _last = path;

    /// <summary>The next frame, or only <paramref name="part"/> of it, to <paramref name="path"/>; <paramref name="saved"/> hears what went wrong, or null.</summary>
    public void Ask(string path, Rect2? part, Action<string?> saved) => _asked.Enqueue((path, part, saved));

    /// <summary>Whether frame <paramref name="frame"/> had a picture taken, which submits <paramref name="commands"/> and waits for them.</summary>
    public bool Take(CommandBuffer commands, int frame)
    {
        bool last = true;
        if (_named)
        {
            _named = false;
            host.TellSaved(Screenshot.SaveNamed(device, commands, target, host.NextShotName));
            return true;
        }
        if (_asked.TryDequeue(out var asked))
        {
            string? problem = null;
            try
            {
                Screenshot.Save(device, commands, target, asked.Path, asked.Part);
            }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
            {
                problem = error.Message; // the frame is submitted by then: only the file failed
            }
            asked.Saved(problem);
            return true;
        }
        if ((_last ?? window.ShotDue(frame, out last)) is not { } path)
            return false;
        GpuTimes.Poll(now: true);
        Console.WriteLine(host.DrawnCounts);
        Screenshot.Save(device, commands, target, path);
        Console.WriteLine($"Saved {path}");
        if (last)
            host.Quit();
        return true;
    }
}
