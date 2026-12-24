using System;
using System.Collections.Generic;
using XSlang.Compiler;

namespace XSlang;

/// <summary>
/// The one field of an indexed or link component (<c>indexed component Team { uint team; }</c>,
/// <c>link component Owner { Entity target; }</c>), read from its body text.
/// </summary>
internal static class ComponentField
{
    /// <summary>The IR of a declared component; an indexed or link one also names its one field and that field's type.</summary>
    public static SpineComponent Spine(ComponentItem comp, XsFile file, string? module)
    {
        string body = comp.Body.Of(file.Text);
        if (SavedInside(body) is { } line)
            throw new XsError(file.Label, BodyLine(comp.Body, file) + line, $"a save keeps whole components, not single fields: write '[Saved] component {comp.Name}'");
        string? field = null, valueType = null;
        if (comp.Index != ComponentIndexKind.None)
        {
            bool link = comp.Index == ComponentIndexKind.Link;
            if (OneField(body) is not var (type, name) || (link ? type != "Entity" : !IsValueType(type)))
                throw new XsError(file.Label, comp.Line, link
                    ? $"link component {comp.Name} holds one Entity field: link component {comp.Name} {{ Entity target; }}"
                    : $"indexed component {comp.Name} holds one uint, int or float field: indexed component {comp.Name} {{ uint key; }}");
            (field, valueType) = (name, type);
        }
        return new SpineComponent(comp.Name, comp.IsPublic, body, comp.Line, file.Label, module, comp.Index, field, valueType,
            comp.AttributeList.Any(attribute => attribute.Name == "Saved"), BodyLine(comp.Body, file))
            { Uncompared = comp.AttributeList.Any(attribute => attribute.Name == "Uncompared"), CanSwitch = comp.AttributeList.Any(attribute => attribute.Name == "CanSwitch") };
    }

    /// <summary>How many lines into a component's body <c>[Saved]</c> stands on a field, where it would do nothing; null when it doesn't.</summary>
    private static int? SavedInside(string body)
    {
        if (!body.Contains("Saved", StringComparison.Ordinal))
            return null;
        List<Token> tokens = Lexer.Read(body, "component");
        int at = tokens.FindIndex(t => t.Is("Saved"));
        return at > 0 && tokens[at - 1].Is("[") ? body.AsSpan(0, tokens[at].Start).Count('\n') : null;
    }

    /// <summary>The line of <paramref name="file"/> a declaration's body starts on: its <c>{</c>'s, not always its name's.</summary>
    public static int BodyLine(Span body, XsFile file) => file.Text.AsSpan(0, body.Start).Count('\n') + 1;

    /// <summary>
    /// The component's single field as (type, name), or null when its body is anything but one field declaration (a second
    /// field, a method, a missing semicolon). A field may carry a default initialiser (<c>= value</c>).
    /// </summary>
    public static (string Type, string Name)? OneField(string body)
    {
        List<Token> tokens = Lexer.Read(body, "component");
        if (tokens.Count < 3 || !tokens[0].IsWord || !tokens[1].IsWord)
            return null;
        if (tokens[2].Is(";"))
            return tokens.Count == 3 ? (tokens[0].Text, tokens[1].Text) : null;
        if (!tokens[2].Is("="))
            return null;
        int depth = 0;
        for (int k = 3; k < tokens.Count; k++)
        {
            Token token = tokens[k];
            depth += token.Is("(") || token.Is("[") || token.Is("{") ? 1 : token.Is(")") || token.Is("]") || token.Is("}") ? -1 : 0;
            if (depth == 0 && token.Is(";"))
                return k == tokens.Count - 1 ? (tokens[0].Text, tokens[1].Text) : null;
        }
        return null;
    }

    /// <summary>Whether <paramref name="type"/> is a scalar an indexed value component can hold.</summary>
    public static bool IsValueType(string type) => type is "uint" or "int" or "float";
}
