using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>An outbox's rows the host read back: each a row's words, and the frame they were emitted and heard.</summary>
internal sealed record XsHeard(XsChannel Channel, uint[][] Rows, long Emitted, long Heard);

/// <summary>
/// The XSlang prototype's side of the CPU/GPU line. Before a frame runs it uploads the inboxes' rows and zeroes the
/// outboxes' counts; after, it copies the outboxes into a ring of readback buffers. A slot is read when it comes round
/// again, <see cref="Late"/> frames on: past the frames SDL_GPU keeps in flight, so the GPU is done with it. That wait
/// is the readback latency the README talks about, here made plain.
/// </summary>
internal sealed class XsChannels : IDisposable
{
    /// <summary>Slots in the readback ring.</summary>
    public const int Late = 4;

    private readonly GraphicsDevice _device;
    private readonly XsProgram _program;
    private readonly XsChannel[] _inboxes, _outboxes;
    private readonly TransferBuffer? _upload;
    private readonly uint _outBytes;
    private readonly TransferBuffer?[] _ring = new TransferBuffer?[Late];
    private readonly long[] _ringFrame = [-1, -1, -1, -1];

    public XsChannels(GraphicsDevice device, XsProgram program)
    {
        (_device, _program) = (device, program);
        _inboxes = [.. program.Channels.Where(channel => channel.Inbox)];
        _outboxes = [.. program.Channels.Where(channel => !channel.Inbox)];
        uint upload = (uint)(_inboxes.Sum(channel => channel.TotalWords) + _outboxes.Length) * 4;
        _outBytes = (uint)_outboxes.Sum(channel => channel.TotalWords) * 4;
        if (upload > 0)
            _upload = TransferBuffer.Create<byte>(device, "xslang inboxes", TransferBufferUsage.Upload, upload);
    }

    /// <summary>Forgets what the ring holds, as a fresh world does.</summary>
    public void Reset() => Array.Fill(_ringFrame, -1);

    /// <summary>The slot this frame will write, read first if it holds a frame the GPU has finished.</summary>
    public void Drain(long frame, Action<XsHeard> heard)
    {
        int slot = (int)(frame % Late);
        if (_ringFrame[slot] < 0 || _ring[slot] is not { } held)
            return;
        long emitted = _ringFrame[slot];
        _ringFrame[slot] = -1;
        Span<uint> words = held.Map<uint>(cycle: false);
        int at = 0;
        foreach (XsChannel outbox in _outboxes)
        {
            int count = (int)Math.Min(words[at], outbox.Capacity), size = outbox.Words;
            var rows = new uint[count][];
            for (int r = 0; r < count; r++)
                rows[r] = words.Slice(at + 1 + r * size, size).ToArray();
            if (count > 0)
                heard(new XsHeard(outbox, rows, emitted, frame));
            at += (int)outbox.TotalWords;
        }

        held.Unmap();
    }

    /// <summary>Writes each inbox's rows (as words) and an empty count for each outbox into the world.</summary>
    public void Upload(CommandBuffer commands, Buffer world, IReadOnlyDictionary<string, List<uint[]>> inbox)
    {
        if (_upload is null)
            return;
        Span<uint> words = _upload.Map<uint>(cycle: true);
        words.Clear();
        int at = 0;
        foreach (XsChannel channel in _inboxes)
        {
            List<uint[]> rows = inbox.TryGetValue(channel.Name, out List<uint[]>? given) ? given : [];
            int count = (int)Math.Min(rows.Count, channel.Capacity);
            words[at] = (uint)count;
            for (int r = 0; r < count; r++)
                rows[r].AsSpan(0, channel.Words).CopyTo(words[(at + 1 + r * channel.Words)..]);
            at += (int)channel.TotalWords;
        }

        _upload.Unmap();
        CopyPass copy = commands.BeginCopyPass();
        uint from = 0;
        foreach (XsChannel channel in _inboxes)
        {
            copy.UploadToBuffer(new TransferBufferLocation(_upload.Handle, from), new BufferRegion(world, XsEmit.Offset(_program, channel), channel.TotalWords * 4), false);
            from += channel.TotalWords * 4;
        }

        foreach (XsChannel channel in _outboxes)
        {
            copy.UploadToBuffer(new TransferBufferLocation(_upload.Handle, from), new BufferRegion(world, XsEmit.Offset(_program, channel), 4), false);
            from += 4;
        }

        commands.EndCopyPass(copy);
    }

    /// <summary>After the frame: every outbox copied into this frame's slot of the ring.</summary>
    public void Download(CommandBuffer commands, Buffer world, long frame)
    {
        if (_outBytes == 0)
            return;
        int slot = (int)(frame % Late);
        TransferBuffer into = _ring[slot] ??= TransferBuffer.Create<byte>(_device, "xslang outboxes", TransferBufferUsage.Download, _outBytes);
        CopyPass copy = commands.BeginCopyPass();
        uint to = 0;
        foreach (XsChannel channel in _outboxes)
        {
            copy.DownloadFromBuffer(new BufferRegion(world, XsEmit.Offset(_program, channel), channel.TotalWords * 4), new TransferBufferLocation(into.Handle, to));
            to += channel.TotalWords * 4;
        }

        commands.EndCopyPass(copy);
        _ringFrame[slot] = frame;
    }

    public void Dispose()
    {
        _upload?.Dispose();
        foreach (TransferBuffer? held in _ring)
            held?.Dispose();
    }
}
