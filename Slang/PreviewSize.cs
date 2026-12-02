using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A stack's declared output pixel size via <c>[Size(width, height)]</c> (or <c>[Size(n)]</c>
/// for a square). Used by the Shader IDE to render previews at the stack's exact resolution
/// and aspect ratio, and by offscreen hosts (such as the animated window icon).
/// </summary>
public static class PreviewSize
{
    private const int Most = 4096;

    /// <summary>The declared <c>[Target(w)]</c> or <c>[Target(w, h)]</c> outside comments, clamped to 1..4096; null without one.</summary>
    public static (int Width, int Height)? Of(string source)
    {
        Match match = Regex.Match(Blanked(source), @"\[\s*Target\s*\(\s*(\d+)(?:\s*,\s*(\d+))?\s*\)\s*\]");
        if (!match.Success)
            return null;
        int width = Math.Clamp(int.Parse(match.Groups[1].Value), 1, Most);
        int height = match.Groups[2].Success && int.TryParse(match.Groups[2].Value, out int parsed) && parsed > 0
            ? Math.Clamp(parsed, 1, Most)
            : width;
        return (width, height);
    }

    /// <summary>Fits a <paramref name="width"/>×<paramref name="height"/> rectangle centered inside <paramref name="box"/>, preserving aspect ratio.</summary>
    public static Rect2 Fit(Rect2 box, int width, int height)
    {
        if (width <= 0 || height <= 0 || box.Size.X <= 0f || box.Size.Y <= 0f)
            return box;
        float scale = MathF.Min(box.Size.X / width, box.Size.Y / height);
        Vector2 size = new(width * scale, height * scale);
        Vector2 pos = box.Position + (box.Size - size) * 0.5f;
        return new Rect2(pos, size);
    }

    private static string Blanked(string source) =>
        Regex.Replace(source, @"/\*.*?\*/|//[^\n]*", comment => new string(' ', comment.Length), RegexOptions.Singleline);
}
