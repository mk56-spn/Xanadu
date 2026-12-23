using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Xanadu.Serialisation.Osu;

/// <summary>An <c>.osu</c> file's lines by section, with its <c>key: value</c> pairs read on demand.</summary>
public sealed class OsuFile
{
    private readonly Dictionary<string, List<string>> _sections = new(StringComparer.OrdinalIgnoreCase);

    public static OsuFile Read(ReadOnlySpan<byte> bytes)
    {
        var file = new OsuFile();
        List<string>? now = null;
        foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n'))
        {
            string line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                string name = line[1..^1];
                if (!file._sections.TryGetValue(name, out now))
                    file._sections[name] = now = [];
            }
            else
                now?.Add(line);
        }

        return file;
    }

    public IReadOnlyList<string> Lines(string section) => _sections.TryGetValue(section, out List<string>? lines) ? lines : [];

    /// <summary>The value of <paramref name="key"/>, or an empty string.</summary>
    public string Text(string section, string key)
    {
        foreach (string line in Lines(section))
        {
            int colon = line.IndexOf(':');
            if (colon > 0 && line.AsSpan(0, colon).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return line[(colon + 1)..].Trim();
        }

        return "";
    }

    public double Number(string section, string key, double otherwise) => Number(Text(section, key), otherwise);

    /// <summary>A sound file's name as it is looked up: without its type, in small letters.</summary>
    public static string SoundName(string file) => (file.LastIndexOf('.') is > 0 and var dot ? file[..dot] : file).ToLowerInvariant();

    /// <summary>The number a field holds; <paramref name="otherwise"/> when it holds none, or one that isn't finite.</summary>
    internal static double Number(string text, double otherwise) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : otherwise;

    /// <summary>The number in field <paramref name="at"/> of a line cut at its commas or colons.</summary>
    internal static double Field(string[] parts, int at, double otherwise) => at < parts.Length ? Number(parts[at], otherwise) : otherwise;

    internal static int Whole(string[] parts, int at, int otherwise) => (int)Math.Clamp(Field(parts, at, otherwise), int.MinValue, int.MaxValue);
}
