using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>What an attribute is put on, so the ones that fit where the caret is come first.</summary>
internal enum AttributePlace
{
    /// <summary>Not known (nothing follows yet, a struct): every attribute fits as well as any other.</summary>
    Any,
    Function,
    /// <summary>A resource or a uniform: a declaration with no brackets.</summary>
    Resource,
    /// <summary>A loop or a branch inside a body.</summary>
    Loop,
    /// <summary>A function's parameter.</summary>
    Parameter,
    /// <summary>A system (<c>system name …</c>).</summary>
    System,
}

/// <summary>
/// Every attribute completion knows: the library's (<c>*Attribute</c> structs, put on what their
/// <c>__AttributeUsage</c> says) and Xanadu's and Slang's own (<see cref="SlangAttributes.BuiltIns"/>), each with
/// where it goes, and reading the caret for them: typing a name after <c>[</c>, the place the attribute is for,
/// and being inside one's brackets (<c>[Pass(over: |</c>), where its keys and the stack's resources are wanted.
/// </summary>
internal sealed partial class SlangAttributeTable
{
    private static readonly HashSet<string> OnFunctions =
    [
        "Pass", "Schedule", "mutating", "shader", "numthreads", "ForceInline", "earlydepthstencil", "Differentiable",
        "NoDiffThis", "ForwardDerivative", "BackwardDerivative", "outputtopology", "maxvertexcount",
        "Threads", "Groups", "Where", "LastFrame", "Blend", "Meshlet", "Corners", "Grid",
    ];

    private static readonly HashSet<string> OnLoops = ["unroll", "loop", "branch", "flatten"];
    private static readonly HashSet<string> OnSystems = ["Opaque", "OrderDepth"];
    private static readonly HashSet<string> Anywhere = ["Block", "Scratch", "__AttributeUsage"];

    private readonly Dictionary<string, AttributePlace> _places = new(StringComparer.Ordinal);

    /// <summary>The library's attributes by short name, for hovering.</summary>
    public Dictionary<string, Completion> Library { get; } = new(StringComparer.Ordinal);

    [GeneratedRegex(@"_AttributeTargets\.(\w+)[^\[]*$")]
    private static partial Regex Usage();

    [GeneratedRegex(@"\[\s*([A-Za-z_][\w:]*)?$")]
    private static partial Regex Naming();

    [GeneratedRegex(@"(\w+)\s*:")]
    private static partial Regex Key();

    [GeneratedRegex(@"^\s*(for|while|if|switch|do)\b")]
    private static partial Regex Statement();

    [GeneratedRegex(@"^\s*(?:(?:public|static|inline|internal)\s+)*[A-Za-z_][\w<>, ]*?\s+[A-Za-z_]\w*\s*\(")]
    private static partial Regex FunctionStart();

    [GeneratedRegex(@"^\s*(?:(?:uniform|static|const|public|groupshared)\s+)*[A-Za-z_][\w<>, ]*?\s+[A-Za-z_]\w*\s*(?:\[[^\]]*\]\s*)?[;=]")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]\s*)+$")]
    private static partial Regex AttributesOnly();

    /// <summary>A library <c>*Attribute</c> struct starting at <paramref name="at"/> in <paramref name="source"/> and closing at <paramref name="end"/>.</summary>
    public void Add(string name, string source, int at, int end, string? doc)
    {
        Library[name] = SlangAttributes.FromStruct(name, source[at..end], doc);
        Match usage = Usage().Match(source[Math.Max(0, at - 200)..at]);
        _places[name] = usage.Groups[1].Value switch
        {
            "Function" => AttributePlace.Function,
            "Var" => AttributePlace.Resource,
            "Param" => AttributePlace.Parameter,
            _ => AttributePlace.Any,
        };
    }

    /// <summary>Every attribute with where it goes, written in with its brackets when it takes arguments.</summary>
    public IEnumerable<(Completion Attribute, AttributePlace Place)> All()
    {
        foreach ((string name, Completion attribute) in Library)
            yield return (Written(attribute), _places.GetValueOrDefault(name));
        foreach ((string name, (string detail, string doc)) in SlangAttributes.BuiltIns)
        {
            if (Library.ContainsKey(name))
                continue;
            AttributePlace place = OnFunctions.Contains(name) ? AttributePlace.Function
                : OnLoops.Contains(name) ? AttributePlace.Loop
                : OnSystems.Contains(name) ? AttributePlace.System
                : Anywhere.Contains(name) ? AttributePlace.Any
                : AttributePlace.Resource;
            yield return (Written(new Completion(name, CompletionKind.Attribute, detail, Doc: doc)), place);
        }
    }

    /// <summary>
    /// Inside an attribute's brackets, where a key can start (after its <c>(</c> or a <c>,</c>): each key it takes that
    /// isn't given yet, written in with its colon.
    /// </summary>
    public IEnumerable<Completion> KeysLeft(string attribute, string before)
    {
        if (!Regex.IsMatch(before, @"[(,]\s*$"))
            yield break;
        string given = before[(before.LastIndexOf('[') + 1)..];
        foreach (string key in Keys(attribute))
        {
            if (!Regex.IsMatch(given, $@"\b{key}\s*:"))
                yield return new Completion(key, CompletionKind.Field, $"[{attribute}] key", Text: key + ": ");
        }
    }

    private static Completion Written(Completion attribute) =>
        attribute with { Text = attribute.Detail.Length > 0 ? attribute.Name + Completion.CallText : attribute.Name };

    /// <summary>The keys an attribute takes by name (<c>[Pass(over: …)]</c> → over, groups), from its signature.</summary>
    private static IEnumerable<string> Keys(string attribute) =>
        SlangAttributes.BuiltIns.TryGetValue(attribute, out var builtIn)
            ? Key().Matches(builtIn.Detail).Select(key => key.Groups[1].Value).Distinct()
            : [];

    /// <summary>Whether an attribute's name is being typed (just after its <c>[</c>), and what of it so far.</summary>
    public static bool Typing(string before, out string typed)
    {
        Match match = Naming().Match(before);
        typed = match.Success ? match.Groups[1].Value : "";
        return match.Success && SlangAttributes.IsAttributeBracket(before, match.Index);
    }

    /// <summary>The attribute whose brackets the caret is in (<c>[Pass(over: |</c> → Pass), or null.</summary>
    public static string? Inside(string before)
    {
        int depth = 0;
        for (int i = before.Length - 1; i >= 0; i--)
        {
            char c = before[i];
            if (c is ')' or ']')
                depth++;
            else if (c is '[' && depth > 0)
                depth--;
            else if (c == '[')
                return null;
            else if (c == '(' && depth > 0)
                depth--;
            else if (c == '(')
            {
                int end = i;
                while (end > 0 && char.IsWhiteSpace(before[end - 1]))
                    end--;
                int start = end;
                while (start > 0 && (char.IsLetterOrDigit(before[start - 1]) || before[start - 1] is '_' or ':'))
                    start--;
                int bracket = start - 1;
                while (bracket >= 0 && char.IsWhiteSpace(before[bracket]))
                    bracket--;
                return start < end && bracket >= 0 && before[bracket] == '[' && SlangAttributes.IsAttributeBracket(before, bracket)
                    ? before[start..end]
                    : null;
            }
        }

        return null;
    }

    /// <summary>
    /// What the attribute being typed at (<paramref name="line"/>, <paramref name="column"/>) is for: what follows it on
    /// its line, or on the next lines that aren't only attributes; a parameter when it sits in an open bracket.
    /// </summary>
    public static AttributePlace PlaceAt(IReadOnlyList<string> code, int line, int column)
    {
        if (line < 0 || line >= code.Count)
            return AttributePlace.Any;
        string text = code[line];
        string before = text[..Math.Min(column, text.Length)];
        if (before.Count(c => c == '(') > before.Count(c => c == ')'))
            return AttributePlace.Parameter;

        string rest = text[Math.Min(column, text.Length)..];
        int close = rest.LastIndexOf(']');
        string follows = close >= 0 ? rest[(close + 1)..] : "";
        for (int next = line + 1; follows.Trim().Length == 0 && next < code.Count; next++)
        {
            if (code[next].Trim().Length > 0 && !AttributesOnly().IsMatch(code[next]))
                follows = code[next];
        }

        follows = Regex.Replace(follows, @"^\s*(?:\[[^\]]*\]\s*)+", "");
        if (Statement().IsMatch(follows))
            return AttributePlace.Loop;
        if (follows.TrimStart().StartsWith("struct", StringComparison.Ordinal))
            return AttributePlace.Any;
        if (Regex.IsMatch(follows, @"^\s*system\s"))
            return AttributePlace.System;
        if (FunctionStart().IsMatch(follows) && !follows[..follows.IndexOf('(')].Contains('='))
            return AttributePlace.Function;
        return Declaration().IsMatch(follows) ? AttributePlace.Resource : AttributePlace.Any;
    }
}
