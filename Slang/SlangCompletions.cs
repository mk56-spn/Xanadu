using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

public enum CompletionKind
{
    Field,
    Method,
    Function,
    Constant,
    Type,
    EnumValue,
    Keyword,
    Namespace,
    Variable,
    Attribute,
    /// <summary>A live template (<see cref="CodeTemplate"/>): a whole function or statement, written out with its fields.</summary>
    Snippet,
}

/// <summary>
/// One thing completion offers: its name, what it is, a short signature or type, a colour for colour
/// constants, and what its <c>///</c> comment says (paragraphs and code lines split by '\n'), for hovering.
/// </summary>
public readonly record struct Completion(string Name, CompletionKind Kind, string Detail, Vector4? Swatch = null, string? Doc = null, string? Text = null)
{
    /// <summary>
    /// What a call's <see cref="Text"/> adds to its name: the brackets, the caret between. <see cref="Text"/> is a
    /// template body (<c>$field$</c>, <c>$END$</c> for the caret; see <c>TextTemplate</c>).
    /// </summary>
    public const string CallText = "($END$)";

    /// <summary>How hovering names it: a call with its signature, a value with its type first.</summary>
    public string Header => Kind switch
    {
        CompletionKind.Function or CompletionKind.Method => Name + Detail,
        // A struct's constructor makes one of it.
        CompletionKind.Type when Detail.StartsWith('(') => Name + Detail + " → " + Name,
        CompletionKind.Type => Detail + " " + Name,
        CompletionKind.EnumValue => Detail + "." + Name,
        CompletionKind.Namespace => "namespace " + Name,
        CompletionKind.Attribute => Detail.Length > 0 ? $"[{Name}({Detail})]" : $"[{Name}]",
        CompletionKind.Snippet => Detail,
        _ => Detail + " " + Name,
    };
}

/// <summary>
/// Completion for the shader editor, built from the shader library's own source
/// and a light scan of the code being edited. Three layers:
/// <list type="number">
/// <item><b>Model</b> (<c>.Library</c>, <c>.Code</c>): what the library and the code declare,
/// which structs implement which interface, what each call's parameters are.</item>
/// <item><b>Caret</b> (<c>.Caret</c>): where the caret is, worked out once: after a dot, typing a
/// word, giving a new name, at the start of a line, and where a value starts, what type it wants.</item>
/// <item><b>Rules</b> (<c>.Rules</c>): each offers candidates at a <see cref="Tier"/>; one ranking
/// here orders, merges and trims them. A new behaviour is a rule or a tag, never a branch here.</item>
/// </list>
/// </summary>
public sealed partial class SlangCompletions
{
    /// <param name="provided">Names the host declares for the code, with their types.</param>
    public static SlangCompletions FromSources(
        IEnumerable<string> sources, ShaderConstants constants, IEnumerable<(string Name, string Type, string? Doc)>? provided = null)
    {
        var completions = new SlangCompletions();
        foreach (string source in sources)
            completions.Read(source, constants);
        completions.InheritInterfaces();
        foreach ((string name, string type, string? doc) in provided ?? [])
            completions._provided.Add(new Completion(name, CompletionKind.Variable, type + " · provided", Doc: doc));
        foreach (List<Completion> members in completions._scopes.Values)
            members.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return completions;
    }

    /// <summary>
    /// What may follow the dot just before the caret, or complete the word
    /// being typed, filtered by what is typed; null when there is nothing to
    /// offer. <paramref name="start"/> is the column where the typed part begins.
    /// </summary>
    public List<Completion>? At(string beforeCaret, IReadOnlyList<string> code, out int start, int caretLine = -1)
    {
        Learn(code);
        Caret caret = Locate(beforeCaret, code, caretLine);
        start = caret.Start;
        if (caret.Where == Where.Nowhere)
            return null;

        var offers = new List<Offer>();
        if (caret.Where == Where.Member)
            OfferMembers(caret, offers);
        else if (caret.Where == Where.Attribute)
            OfferAttributes(caret, offers);
        else if (caret.Attribute is not null)
            OfferAttributeArguments(caret, code, offers);
        else if (OfferSnippets(caret, code, offers, out int lineStart))
            start = lineStart;
        else
        {
            OfferTypedValues(caret, code, offers);
            OfferExpected(caret, offers);
            OfferFamilies(caret, offers);
            OfferWords(caret, code, offers);
        }

        return CompletionRanking.Ranked(caret.Typed, offers);
    }
}
