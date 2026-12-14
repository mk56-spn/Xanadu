using System.Collections.Generic;
using Xanadu.Audio;
using Xanadu.Storage.Audio;

namespace Xanadu.Logic.Audio;

/// <summary>Decodes and analyses an audio file for the editor's timeline, once per file.</summary>
public static class WaveformLoader
{
    /// <summary>Enough for the highs band, and half the work of decoding at full rate.</summary>
    private const int SampleRate = 22050;

    private const int MaxCached = 12;

    private static readonly Dictionary<string, WaveformData> Cache = [];

    public static WaveformData? Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        if (AudioFiles.Find(path) is not { } filePath)
            return null;

        if (Cache.TryGetValue(filePath, out WaveformData? cached))
            return cached;

        using AudioStreamDecoder? decoder = AudioStreamDecoder.OpenFile(filePath, SampleRate, 1);
        if (decoder is null)
            return null;

        WaveformData data = WaveformAnalyzer.Analyze(decoder);
        if (Cache.Count >= MaxCached)
            Cache.Clear();

        Cache[filePath] = data;
        return data;
    }
}
