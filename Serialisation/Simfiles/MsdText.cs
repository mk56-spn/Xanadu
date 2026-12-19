using System.Collections.Generic;
using System.Text;

namespace Xanadu.Serialisation.Simfiles;

/// <summary>One <c>#NAME:value:value;</c> of a simfile: its name in capitals, and its values, at least one.</summary>
internal readonly record struct MsdTag(string Name, string[] Values);

/// <summary>
/// The text under <c>.sm</c> and <c>.ssc</c>: tags between <c>#</c> and <c>;</c>, values split by <c>:</c>,
/// <c>//</c> comments to the line's end, and <c>\</c> before a character that is meant as it is. Files in the wild
/// forget semicolons, so a <c>#</c> that starts a line also ends the tag before it, as StepMania reads it.
/// </summary>
internal static class MsdText
{
    public static List<MsdTag> Read(byte[] bytes)
    {
        string text = Decode(bytes).ReplaceLineEndings("\n");
        var tags = new List<MsdTag>();
        var values = new List<string>();
        var value = new StringBuilder();
        bool inTag = false;
        bool lineStart = true;

        void EndTag()
        {
            values.Add(value.ToString());
            value.Clear();
            string name = values[0].Trim().ToUpperInvariant();
            tags.Add(new MsdTag(name, values.Count > 1 ? [.. values[1..]] : [""]));
            values.Clear();
            inTag = false;
        }

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                int end = text.IndexOf('\n', i);
                i = (end < 0 ? text.Length : end) - 1;
                continue;
            }

            bool startsLine = lineStart;
            lineStart = c == '\n' || (lineStart && char.IsWhiteSpace(c));
            if (c == '#' && (!inTag || startsLine))
            {
                if (inTag)
                    EndTag();
                inTag = true;
            }
            else if (!inTag)
            {
                continue;
            }
            else if (c == ';')
            {
                EndTag();
            }
            else if (c == ':')
            {
                values.Add(value.ToString());
                value.Clear();
            }
            else if (c == '\\' && i + 1 < text.Length)
            {
                value.Append(text[++i]);
            }
            else
            {
                value.Append(c);
            }
        }

        if (inTag)
            EndTag();
        return tags;
    }

    /// <summary>UTF-8, or Latin-1 for the old files that aren't.</summary>
    private static string Decode(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }
}
