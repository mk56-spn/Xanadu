using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Xanadu.Audio;

/// <summary>
/// Streaming offline audio decoder (WAV, FLAC, gapless MP3, OGG Vorbis, Opus).
/// Decodes in small chunks without allocating full-song LOH arrays.
/// </summary>
public sealed unsafe class AudioStreamDecoder : IDisposable
{
    private nint _handle;
    private bool _disposed;

    public int SampleRate { get; }
    public int Channels { get; }
    public ulong LengthFrames { get; }

    private AudioStreamDecoder(nint handle)
    {
        _handle = handle;
        SampleRate = (int)NativeInterop.DecoderGetSampleRate(handle);
        Channels = (int)NativeInterop.DecoderGetChannels(handle);
        LengthFrames = NativeInterop.DecoderGetLengthFrames(handle);
    }

    public static AudioStreamDecoder? OpenFile(string path, int targetSampleRate = 0, int targetChannels = 1)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        byte[] pathBytes = Encoding.UTF8.GetBytes(path + '\0');
        nint handle;
        fixed (byte* ptr = pathBytes)
            handle = NativeInterop.DecoderOpenFile(ptr, (uint)Math.Max(0, targetSampleRate), (uint)Math.Max(1, targetChannels));

        return handle == 0 ? null : new AudioStreamDecoder(handle);
    }

    public static AudioStreamDecoder? OpenMemory(ReadOnlySpan<byte> data, int targetSampleRate = 0, int targetChannels = 1)
    {
        if (data.IsEmpty)
            return null;

        nint handle;
        fixed (byte* ptr = data)
            handle = NativeInterop.DecoderOpenMemory(ptr, (nuint)data.Length, (uint)Math.Max(0, targetSampleRate), (uint)Math.Max(1, targetChannels));

        return handle == 0 ? null : new AudioStreamDecoder(handle);
    }

    public static AudioStreamDecoder? OpenStream(Stream stream, int targetSampleRate = 0, int targetChannels = 1)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return OpenMemory(ms.GetBuffer().AsSpan(0, (int)ms.Length), targetSampleRate, targetChannels);
    }

    /// <summary>Reads up to <paramref name="destination"/>.Length / <see cref="Channels"/> frames into <paramref name="destination"/>.</summary>
    public int ReadFrames(Span<float> destination)
    {
        if (_disposed || destination.IsEmpty || Channels <= 0)
            return 0;

        ulong maxFrames = (ulong)(destination.Length / Channels);
        if (maxFrames == 0)
            return 0;

        fixed (float* ptr = destination)
            return (int)NativeInterop.DecoderReadFrames(_handle, ptr, maxFrames);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_handle != 0)
        {
            NativeInterop.DecoderDestroy(_handle);
            _handle = 0;
        }
    }
}

/// <summary>Decodes an audio file, memory buffer, or stream to mono floats at a chosen sample rate.</summary>
public static class AudioDecoder
{
    public static float[]? DecodeMono(string path, int sampleRate)
    {
        using AudioStreamDecoder? decoder = AudioStreamDecoder.OpenFile(path, sampleRate, 1);
        return decoder is null ? null : ReadAll(decoder);
    }

    public static float[]? DecodeMono(ReadOnlySpan<byte> data, int sampleRate)
    {
        using AudioStreamDecoder? decoder = AudioStreamDecoder.OpenMemory(data, sampleRate, 1);
        return decoder is null ? null : ReadAll(decoder);
    }

    public static float[]? DecodeMono(Stream stream, int sampleRate)
    {
        using AudioStreamDecoder? decoder = AudioStreamDecoder.OpenStream(stream, sampleRate, 1);
        return decoder is null ? null : ReadAll(decoder);
    }

    private static float[]? ReadAll(AudioStreamDecoder decoder)
    {
        var list = decoder.LengthFrames > 0 && decoder.LengthFrames < int.MaxValue
            ? new List<float>((int)decoder.LengthFrames)
            : new List<float>(65536);

        float[] chunk = new float[65536];
        while (true)
        {
            int read = decoder.ReadFrames(chunk);
            if (read <= 0)
                break;

            list.AddRange(chunk.AsSpan(0, read));
        }

        return list.Count == 0 ? null : [.. list];
    }
}
