using System.Collections.Generic;
using System.Net.Sockets;
using Xanadu.Ui.Systems;

namespace Xanadu.Host.Control;

/// <summary>
/// Lets a program use this exe as a person does (Tools/UiMcp, an agent's hands and eyes): it asks over <see cref="ControlSocket"/>,
/// its steps go in as SDL events over the next frames (<see cref="ControlStep"/>), and it is answered with a picture and what the
/// console said meanwhile. Every Debug build listens; one that isn't asked anything pays an empty queue a frame.
/// </summary>
internal sealed class HostControl : IDisposable
{
    /// <summary>After the last step, how long what it set off has to come round through the GPU before the picture is taken.</summary>
    private const int SettleFrames = 16, SettleMs = 150;

    private readonly HostApp _host;
    private readonly HostShots _shots;
    private readonly bool _unseen;
    private readonly ControlSocket _socket = new();
    private readonly ConsoleTap _console = ConsoleTap.Open();
    private (Socket Asker, ControlRequest Request)? _now;
    private IEnumerator<int>? _steps;
    private int _frame, _wait;

    private HostControl(HostApp host, HostShots shots, bool unseen) => (_host, _shots, _unseen) = (host, shots, unseen);

    /// <summary>Starts listening; null in a Release build, or where the socket can't be made.</summary>
    public static HostControl? Start(HostApp host, HostShots shots, bool unseen)
    {
#if DEBUG
        try
        {
            return new HostControl(host, shots, unseen);
        }
        catch (Exception error) when (error is SocketException or System.IO.IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"No control socket: {error.Message}");
        }
#endif
        return null;
    }

    /// <summary>Once an update: the next frame of what was asked.</summary>
    public void Poll()
    {
        _frame++;
        if (_now is null)
        {
            if (!_socket.TryTake(out var asked))
                return;
            _now = asked;
            _steps = Run(asked.Request).GetEnumerator();
            _wait = 0;
        }
        if (_steps is null || --_wait > 0)
            return;
        try
        {
            if (_steps.MoveNext())
            {
                _wait = _steps.Current;
                return;
            }
        }
        catch (ArgumentException error)
        {
            Answer(error.Message);
            return;
        }
        _steps = null;
        ControlRequest request = _now.Value.Request;
        if (request.Shot is { } path)
            _shots.Ask(path, request.Part is [var x, var y, var wide, var high] ? new Rect2(x, y, wide, high) : null, Answer);
        else
            Answer(null);
        if (request.Quit)
            _host.Quit();
    }

    /// <summary>The GPU device is gone: whoever is asking is told, and an unseen run ends here rather than start again and lose it again.</summary>
    public void Lost(Exception error)
    {
        string why = DeviceLoss.Describe(error);
        Answer(null, why);
        if (!_unseen)
            return;
        Console.Error.WriteLine($"Device lost: {why}");
        Dispose();
        DeviceRecovery.ExitNow(3);
    }

    private IEnumerable<int> Run(ControlRequest request)
    {
        if (request.Steps is not { Length: > 0 } steps)
            yield break;
        foreach (ControlStep step in steps)
            foreach (int frames in step.Run(_host, _host.Inputs.Mouse.Scale))
                yield return frames;
        long settled = Environment.TickCount64 + SettleMs;
        yield return SettleFrames;
        while (Environment.TickCount64 < settled)
            yield return 1;
    }

    private void Answer(string? error) => Answer(error, null);

    private void Answer(string? error, string? lost)
    {
        if (_now is not var (asker, request))
            return;
        (_now, _steps) = (null, null);
        (string[] log, long next) = _console.Since(request.Since);
        (int done, int total) = HostPlatform.BackgroundWork?.Progress ?? default;
        ControlSocket.Reply(asker, new ControlReply(error, lost, _host.Loading, [done, total], _frame, log, next));
    }

    public void Dispose() => _socket.Dispose();
}
