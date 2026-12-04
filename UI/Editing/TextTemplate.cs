using System.Collections.Generic;
using System.Text;

namespace Xanadu.Ui.Editing;

/// <summary>One field of an expanded template: its name, and where its text sits in <see cref="TextTemplate.Text"/>.</summary>
public readonly record struct TemplateField(string Name, int Start, int Length);

/// <summary>
/// A live template's body made ready to insert. In the body <c>$name$</c> is a field, written in as its name (or as
/// <c>$name=text$</c> says) and visited in the order the names first appear; every field of one name holds the same text,
/// so editing one edits them all. <c>$END$</c> is where the caret ends up (the body's end without one), and <c>$$</c> a
/// plain dollar. A <c>$</c> that starts no field stays as it is. Every line after the first gets <paramref name="Indent"/>.
/// </summary>
public sealed record TextTemplate(string Text, IReadOnlyList<TemplateField> Fields, int End)
{
    /// <summary>The field that marks the final caret.</summary>
    public const string EndName = "END";

    /// <summary>The field names in the order Tab visits them.</summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            var names = new List<string>();
            foreach (TemplateField each in Fields)
            {
                if (!names.Contains(each.Name))
                    names.Add(each.Name);
            }

            return names;
        }
    }

    /// <summary>The body's fields worked out, each line after the first indented by <paramref name="indent"/>.</summary>
    public static TextTemplate Expand(string body, string indent = "")
    {
        var text = new StringBuilder(body.Length);
        var fields = new List<TemplateField>();
        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        int end = -1;
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '\n')
            {
                text.Append('\n').Append(indent);
                continue;
            }

            if (c != '$')
            {
                text.Append(c);
                continue;
            }

            if (i + 1 < body.Length && body[i + 1] == '$')
            {
                text.Append('$');
                i++;
                continue;
            }

            if (Field(body, i) is not var (name, value, close))
            {
                text.Append('$');
                continue;
            }

            i = close;
            if (name == EndName)
            {
                end = text.Length;
                continue;
            }

            if (value is not null)
                defaults.TryAdd(name, value);
            string written = value ?? defaults.GetValueOrDefault(name) ?? name;
            defaults.TryAdd(name, written);
            fields.Add(new TemplateField(name, text.Length, written.Length));
            text.Append(written);
        }

        return new TextTemplate(text.ToString(), fields, end < 0 ? text.Length : end);
    }

    /// <summary>The field starting at the <c>$</c> at <paramref name="at"/>: its name, its text if given, and its closing <c>$</c>; null when none starts there.</summary>
    private static (string Name, string? Value, int Close)? Field(string body, int at)
    {
        int i = at + 1;
        while (i < body.Length && (char.IsLetterOrDigit(body[i]) || body[i] == '_'))
            i++;
        if (i == at + 1 || i >= body.Length)
            return null;
        string name = body[(at + 1)..i];
        if (body[i] == '$')
            return (name, null, i);
        if (body[i] != '=')
            return null;
        int close = body.IndexOf('$', i + 1);
        int line = body.IndexOf('\n', i + 1);
        if (close < 0 || (line >= 0 && line < close))
            return null;
        return (name, body[(i + 1)..close], close);
    }

    /// <summary>Where an offset of <see cref="Text"/> lands once the text is put in at (<paramref name="line"/>, <paramref name="column"/>).</summary>
    public (int Line, int Column) Place(int offset, int line, int column)
    {
        int lines = 0, lineStart = 0;
        for (int i = 0; i < offset && i < Text.Length; i++)
        {
            if (Text[i] != '\n')
                continue;
            lines++;
            lineStart = i + 1;
        }

        return lines == 0 ? (line, column + offset) : (line + lines, offset - lineStart);
    }
}
