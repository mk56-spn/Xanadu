using System;
using System.Globalization;
using System.Numerics;

namespace Xanadu.Slang.Spine;

/// <summary>What a Spine uniform's <c>[Default(…)]</c> says: as written, for the init pass, and as numbers, for the CPU.</summary>
internal static class SpineDefaults
{
    /// <summary>A uniform's <c>[Default(…)]</c> as numbers, up to four; zero where it has none or one isn't a number.</summary>
    public static Vector4 Value(string attributes)
    {
        float[] v = new float[4];
        string[] parts = Text(attributes)?.Split(',') ?? [];
        for (int i = 0; i < Math.Min(parts.Length, 4); i++)
            float.TryParse(parts[i].Trim().TrimEnd('u', 'U', 'f', 'F'), NumberStyles.Float,
                CultureInfo.InvariantCulture, out v[i]);
        return new Vector4(v[0], v[1], v[2], v[3]);
    }

    /// <summary>The choices <c>[Options("a|b|c")]</c> names, 0 first: the IDE shows the value as a dropdown. Null without one.</summary>
    public static string[]? Options(string attributes) =>
        Text(attributes, "Options(")?.Trim().Trim('"').Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } names
            ? names
            : null;

    /// <summary>What <c>[Default(v)]</c> in a uniform's attributes says; null without one.</summary>
    public static string? Text(string attributes) => Text(attributes, "Default(");

    private static string? Text(string attributes, string opening)
    {
        int at = attributes.IndexOf(opening, StringComparison.Ordinal);
        if (at < 0)
            return null;
        int start = at + opening.Length, depth = 1;
        for (int i = start; i < attributes.Length; i++)
        {
            if (attributes[i] == '(') depth++;
            else if (attributes[i] == ')' && --depth == 0)
                return attributes[start..i];
        }

        return null;
    }
}
