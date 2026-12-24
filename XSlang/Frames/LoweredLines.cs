using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>
/// Where the lines a file took on at its end come from: what a reaction lowers to stands there, and its problems belong
/// where the reaction is written.
/// </summary>
public sealed partial class LoweredLines
{
    private readonly Dictionary<string, (int First, IReadOnlyList<int> From)> _files = new(StringComparer.Ordinal);

    /// <summary>The lines of <paramref name="label"/> from <paramref name="first"/> on, each made for the one in <paramref name="from"/>.</summary>
    internal void Add(string label, int first, IReadOnlyList<int> from) => _files[Plain(label)] = (first, from);

    public bool Any => _files.Count > 0;

    /// <summary>The line an author wrote for <paramref name="line"/> of <paramref name="label"/>: itself, but for added ones.</summary>
    public int At(string label, int line) =>
        _files.TryGetValue(Plain(label), out (int First, IReadOnlyList<int> From) added) && line >= added.First && line - added.First < added.From.Count
            ? added.From[line - added.First] : line;

    public XsError At(XsError e) => new(e.Label, At(e.Label, e.Line), e.Problem);

    /// <summary>A compiler's message with each <c>file.xs(line)</c> and <c>file.xs:line</c> in it moved, and the numbers beside the source it shows.</summary>
    public string InMessage(string message)
    {
        if (!Any)
            return message;
        string[] lines = message.Split('\n');
        string label = "";
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = Place().Replace(lines[i], m =>
            {
                label = m.Groups[1].Value;
                return $"{label}{m.Groups[2].Value}{At(label, int.Parse(m.Groups[3].Value))}";
            });
            lines[i] = Beside().Replace(lines[i], m => At(label, int.Parse(m.Value)).ToString().PadLeft(m.Length));
        }

        return string.Join('\n', lines);
    }

    private static string Plain(string label) => label.Replace('\\', '/');

    [GeneratedRegex(@"([^\s()""':]+\.xs)([(:])(\d+)")]
    private static partial Regex Place();

    [GeneratedRegex(@"^\s*\d+(?=\s*\|)")]
    private static partial Regex Beside();
}
