using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;

namespace Xanadu.Host.Control;

/// <summary>What a program asks of the running exe: its steps done in turn, then a picture if <see cref="Shot"/> names a file for it.</summary>
/// <param name="Part">x, y, width and height of what the picture shows of the frame, in design pixels; null for all of it.</param>
/// <param name="Since">The number of the first console line it hasn't been told.</param>
internal sealed record ControlRequest(ControlStep[]? Steps, string? Shot, float[]? Part, long Since, bool Quit);

/// <summary>What it is told once all that is done.</summary>
/// <param name="Lost">Why the GPU device was lost, which ends the run; null while it is fine.</param>
/// <param name="Building">Shaders built and asked for behind the scenes.</param>
/// <param name="Next">The <see cref="ControlRequest.Since"/> to ask with next.</param>
internal sealed record ControlReply(string? Error, string? Lost, string? Loading, int[] Building, int Frame, string[] Log, long Next);

/// <summary>
/// The local socket a program drives this exe through: <c>$XDG_RUNTIME_DIR/xanadu/&lt;exe&gt;-&lt;pid&gt;.sock</c>, for this
/// user alone. A connection is one <see cref="ControlRequest"/> and its <see cref="ControlReply"/>, a line of JSON each; one that
/// closes with no reply means the exe died. Requests are read on a thread of their own and wait for the main one.
/// </summary>
internal sealed class ControlSocket : IDisposable
{
    /// <summary>The longest request taken, in letters.</summary>
    private const int LongestRequest = 1 << 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Socket _listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
    private readonly ConcurrentQueue<(Socket Asker, ControlRequest Request)> _asked = new();
    private readonly string _path;

    public ControlSocket()
    {
        string home = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime
            ? runtime
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        string folder = Path.Combine(home, "xanadu");
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(folder);
        else
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _path = Path.Combine(folder, $"{System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name}-{Environment.ProcessId}.sock");
        // Left by runs that were killed, or by this one before it restarted itself.
        foreach (string left in Directory.EnumerateFiles(folder, "*.sock"))
            if (left == _path || int.TryParse(Path.GetFileNameWithoutExtension(left).Split('-')[^1], out int pid) && OperatingSystem.IsLinux() && !Directory.Exists($"/proc/{pid}"))
                File.Delete(left);
        _listener.Bind(new UnixDomainSocketEndPoint(_path));
        _listener.Listen();
        new Thread(Listen) { IsBackground = true, Name = "control socket" }.Start();
    }

    public bool TryTake(out (Socket Asker, ControlRequest Request) asked) => _asked.TryDequeue(out asked);

    public static void Reply(Socket asker, ControlReply reply)
    {
        try
        {
            using (asker)
                asker.Send(JsonSerializer.SerializeToUtf8Bytes(reply, Json));
        }
        catch (SocketException)
        {
            // It gave up waiting.
        }
    }

    private void Listen()
    {
        while (true)
        {
            try
            {
                Take(_listener.Accept());
            }
            catch (Exception error) when (error is SocketException or ObjectDisposedException)
            {
                return; // closed
            }
        }
    }

    private void Take(Socket asker)
    {
        asker.ReceiveTimeout = asker.SendTimeout = 2000;
        try
        {
            using var reader = new StreamReader(new NetworkStream(asker));
            var line = new System.Text.StringBuilder();
            for (int letter; line.Length < LongestRequest && (letter = reader.Read()) is not (-1 or '\n');)
                line.Append((char)letter);
            _asked.Enqueue((asker, JsonSerializer.Deserialize<ControlRequest>(line.ToString(), Json) ?? throw new JsonException("an empty request")));
        }
        catch (JsonException error)
        {
            Reply(asker, new ControlReply(error.Message, null, null, [0, 0], 0, [], 0));
        }
        catch (IOException)
        {
            asker.Dispose();
        }
    }

    public void Dispose()
    {
        _listener.Dispose();
        File.Delete(_path);
    }
}
