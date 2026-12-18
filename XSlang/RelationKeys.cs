using System.Text.RegularExpressions;

namespace XSlang;

/// <summary>
/// What a relation's key field is (<see cref="RelationItem.Key"/>): its type as written in the body, and whether that
/// type can key a relation. A key is one 32-bit whole number (<c>uint</c>, <c>int</c>, an enum) or an <c>Entity</c>,
/// which makes the relation a link relation (Friflo's <c>ILinkRelation</c>).
/// </summary>
public static partial class RelationKeys
{
    /// <summary>The type the body declares <paramref name="key"/> with; null when it declares no such field.</summary>
    public static string? TypeOf(string body, string key)
    {
        foreach (Match field in Field().Matches(body))
            if (field.Groups["name"].Value == key)
                return field.Groups["type"].Value;
        return null;
    }

    /// <summary>Whether a key of this type makes a link relation.</summary>
    public static bool IsLink(string type) => type == "Entity";

    /// <summary>Whether <paramref name="type"/> can key a relation: not a float, a bool, a vector, a matrix or 64 bits.</summary>
    public static bool Fits(string type) =>
        IsLink(type) || !(type is "float" or "half" or "double" or "bool" || type.Contains("64") || type.Contains("16") || Shaped().IsMatch(type));

    [GeneratedRegex(@"(?:^|(?<=[;{}\n]))\s*(?:const\s+)?(?<type>[A-Za-z_][\w:]*)\s+(?<name>[A-Za-z_]\w*)\s*(?:=[^;]*)?;")]
    private static partial Regex Field();

    [GeneratedRegex(@"[1-4](?:x[1-4])?$")]
    private static partial Regex Shaped();
}
