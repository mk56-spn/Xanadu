using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Token-based XSlang body lowerer for the 3-Doll Matryoshka Spine (zero regexes).
/// Rewrites <c>spawn</c>, <c>despawn</c>, <c>add ... to ...</c>, <c>remove ... from ...</c>, the tree's
/// <c>add child ... to ... [at ...]</c> and <c>remove child ... from ...</c> (<see cref="SpineTree"/>),
/// <c>is none</c>, <c>frameArena.alloc&lt;T&gt;(n)</c>, <c>merge ... into ...</c>, and <c>raster m</c>
/// into plain Slang against the Spine GPU ABI.
/// </summary>
internal static class SpineBodyLowerer
{
    public static string Lower(
        string body,
        IReadOnlyList<SpineComponentSlot> components,
        IReadOnlyList<SpineTagBit> tags,
        bool isFragment,
        bool isMeshlet = false,
        string? meshPartName = null,
        SpineNames? names = null,
        IReadOnlyList<SpineEventSlot>? events = null,
        IReadOnlyList<SpineIndexSlot>? indexes = null,
        string? label = null,
        int startLine = 0)
    {
        List<XsToken> tokens = Lexer.Read(body, "<spine-body>");
        if (tokens.Count == 0)
            return body;

        var compNames = new HashSet<string>(components.Select(c => c.Name), StringComparer.Ordinal);
        var tagNames = new HashSet<string>(tags.Select(t => t.Name), StringComparer.Ordinal);

        var sb = new StringBuilder(body.Length + 128);
        int pos = 0;
        int mergeSlot = 0;
        // A statement's arguments are code of their own: what they look up is lowered in what the statement became.
        string Inside(string lowered) => Lower(lowered, components, tags, isFragment, isMeshlet, meshPartName, names, events, indexes, label, startLine);

        for (int k = 0; k < tokens.Count; k++)
        {
            XsToken tok = tokens[k];
            bool afterDot = k > 0 && tokens[k - 1].Is(".");
            if (afterDot || !tok.IsWord)
                continue;

            if ((Accessor(tokens, k, compNames, tagNames, names?.Relations, label, startLine, indexes) ?? SpineIndexLookup.Accessor(tokens, k, indexes, components)) is { } accessor)
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append(accessor).Append('(');
                pos = tokens[k + 4].End;
                k += 4;
            }
            else if (names is not null && k + 2 < tokens.Count && tokens[k + 1].Is(".") && tokens[k + 2].IsWord
                && Named(names, tok.Text, tokens[k + 2].Text) is { } named)
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append(named);
                pos = tokens[k + 2].End;
                k += 2;
            }
            else if (SpineEventEmit.TryLower(tokens, k, body, events, out string emitted, out int emitEnd))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append(Inside(emitted));
                pos = tokens[emitEnd].End;
                k = emitEnd;
            }
            else if (names is { Scenes: true } && SpineSceneCalls.TryLower(tokens, k, body, isFragment || isMeshlet, label, startLine, out string sceneCall, out int sceneEnd))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append(sceneCall);
                pos = tokens[sceneEnd].End;
                k = sceneEnd;
            }
            else if (names is not null && SpineRelationOps.TryLower(tokens, k, body, names.Relations, events is not null, out string related, out int relatedEnd))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append(Inside(related));
                pos = tokens[relatedEnd].End;
                k = relatedEnd;
            }
            else if (SpineTree.TryLower(tokens, k, body, out string tree, out int treeEnd))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append(Inside(tree));
                pos = tokens[treeEnd].End;
                k = treeEnd;
            }
            else if (tok.Text == "spawn")
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append("_spineSpawn()");
                pos = tok.End;
            }
            else if (tok.Text == "despawn")
            {
                int semi = FindStop(tokens, k + 1, ";");
                if (semi < tokens.Count)
                {
                    AppendGap(sb, body, ref pos, tok.Start);
                    sb.Append(Inside($"_spineDespawn({body[tokens[k + 1].Start..tokens[semi].Start].Trim()});"));
                    pos = tokens[semi].End;
                    k = semi;
                }
            }
            else if (tok.Text == "add" && TryFindTopLevel(tokens, k + 1, "to", ";", out int toIdx, out int semiIdx))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                (string payload, string to) = (body[tokens[k + 1].Start..tokens[toIdx].Start].Trim(), body[tokens[toIdx + 1].Start..tokens[semiIdx].Start].Trim());
                sb.Append(Inside(SpineWorldStatements.Add(payload, to, compNames, tagNames, tok.Line, label, startLine)));
                pos = tokens[semiIdx].End;
                k = semiIdx;
            }
            else if (tok.Text == "remove" && TryFindTopLevel(tokens, k + 1, "from", ";", out int fromIdx, out int remSemi))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                string what = body[tokens[k + 1].Start..tokens[fromIdx].Start].Trim();
                string entityExpr = body[tokens[fromIdx + 1].Start..tokens[remSemi].Start].Trim();
                if (compNames.Contains(what))
                    sb.Append(Inside($"_spineRemove({entityExpr}, _spineCompBit_{what});"));
                else if (tagNames.Contains(what))
                    sb.Append(Inside($"_spineRemove({entityExpr}, _spineTagBit_{what});"));
                else
                    throw new XsError(label ?? "<spine>", SpineLines.At(tok, startLine), $"remove {what}: {what} isn't a component, tag or relation of the plan");
                pos = tokens[remSemi].End;
                k = remSemi;
            }
            else if (tok.Text == "is" && k + 1 < tokens.Count && tokens[k + 1].Is("none"))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append(".id == 0xFFFFFFFFu");
                pos = tokens[k + 1].End;
                k++;
            }
            else if (tok.Text == "frameArena" && k + 2 < tokens.Count && tokens[k + 1].Is(".") && tokens[k + 2].Is("alloc"))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append("_spineArenaAlloc");
                pos = tokens[k + 2].End;
                k += 2;
            }
            else if (isFragment && tok.Text == "merge")
            {
                int semi = FindStop(tokens, k + 1, ";");
                if (semi < tokens.Count)
                {
                    AppendGap(sb, body, ref pos, tok.Start);
                    string raw = body[tokens[k + 1].Start..tokens[semi].Start];
                    int intoIdx = raw.IndexOf(" into ", StringComparison.Ordinal);
                    string expr = intoIdx >= 0 ? raw[..intoIdx].Trim() : raw.Trim();
                    // What is merged is an expression like any other: inbox counts and other systems' lists lower in it.
                    int offset = expr.Length > 0 ? raw.IndexOf(expr, StringComparison.Ordinal) : -1;
                    int childLine = startLine <= 0 || offset < 0 ? startLine : startLine + body.AsSpan(0, tokens[k + 1].Start + offset).Count('\n');
                    expr = Lower(expr, components, tags, isFragment: false, names: names, indexes: indexes, label: label, startLine: childLine).Trim();
                    sb.Append($"_out.target{mergeSlot++} = {expr};");
                    pos = tokens[semi].End;
                    k = semi;
                }
            }
            else if (isMeshlet && tok.Text == "raster")
            {
                int semi = FindStop(tokens, k + 1, ";");
                int endIdx = semi < tokens.Count ? semi : Math.Min(k + 1, tokens.Count - 1);
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append("/* raster emitted */");
                pos = tokens[endIdx].End;
                k = endIdx;
            }
            else if (isMeshlet && meshPartName is not null && tok.Text == meshPartName
                     && k + 3 < tokens.Count && tokens[k + 1].Is(".") && tokens[k + 3].Is("(")
                     && tokens[k + 2].Text is "setCounts" or "setCorner" or "setTriangle")
            {
                string method = tokens[k + 2].Text;
                int closeParen = FindMatchingParen(tokens, k + 3);
                if (closeParen < tokens.Count)
                {
                    AppendGap(sb, body, ref pos, tok.Start);
                    string argText = body[tokens[k + 3].End..tokens[closeParen].Start].Trim();
                    List<string> args = SplitTopLevelCommas(argText);
                    if (method == "setCounts" && args.Count == 2)
                        sb.Append($"SetMeshOutputCounts({args[0]}, {args[1]})");
                    else if (method == "setCorner" && args.Count >= 3)
                        sb.Append($"_verts[{args[0]}] = {meshPartName}.makeCorner({string.Join(", ", args.Skip(1))})");
                    else if (method == "setTriangle" && args.Count == 4)
                        sb.Append($"_tris[{args[0]}] = uint3({args[1]}, {args[2]}, {args[3]})");
                    else
                        sb.Append(body[tok.Start..tokens[closeParen].End]);
                    pos = tokens[closeParen].End;
                    k = closeParen;
                }
            }
        }

        if (pos < body.Length)
            sb.Append(body.AsSpan(pos));

        return sb.ToString();
    }

    /// <summary>
    /// Only the component accessors in <paramref name="text"/> lowered (<c>get/has/at/set&lt;T&gt;(e)</c>), for helper
    /// functions: they read and write components as system bodies do, but carry no statements of their own to lower.
    /// </summary>
    public static string LowerAccessors(string text, IReadOnlyList<SpineComponentSlot> components, IReadOnlyList<SpineTagBit> tags,
        IReadOnlyList<SpineRelationSlot>? relations = null,
        IReadOnlyList<SpineIndexSlot>? indexes = null,
        string? label = null,
        int startLine = 0)
    {
        if (!text.Contains('<'))
            return text;
        List<XsToken> tokens = Lexer.Read(text, "<spine-helper>");
        var compNames = new HashSet<string>(components.Select(c => c.Name), StringComparer.Ordinal);
        var tagNames = new HashSet<string>(tags.Select(t => t.Name), StringComparer.Ordinal);
        var relationNames = new HashSet<string>((relations ?? []).Select(r => r.Name), StringComparer.Ordinal);
        var sb = new StringBuilder(text.Length + 64);
        int pos = 0;
        for (int k = 0; k < tokens.Count; k++)
        {
            if ((Accessor(tokens, k, compNames, tagNames, relationNames, label, startLine, indexes) ?? SpineIndexLookup.Accessor(tokens, k, indexes, components)) is not { } accessor)
                continue;
            AppendGap(sb, text, ref pos, tokens[k].Start);
            sb.Append(accessor).Append('(');
            pos = tokens[k + 4].End;
            k += 4;
        }

        if (pos < text.Length)
            sb.Append(text.AsSpan(pos));
        return sb.ToString();
    }

    /// <summary>
    /// <c>get&lt;T&gt;(</c>, <c>has&lt;T&gt;(</c>, <c>at&lt;T&gt;(</c> or <c>set&lt;T&gt;(</c> at <paramref name="k"/>, naming a
    /// component (or, for <c>has</c>, a tag) of the plan, or those and <c>count</c> and <c>relations</c> naming a relation
    /// (SpineRelationOps): the ABI function it calls (SpineAbi); null for anything else.
    /// </summary>
    private static string? Accessor(List<XsToken> tokens, int k, HashSet<string> components, HashSet<string> tags, IReadOnlySet<string>? relations,
        string? label = null, int startLine = 0, IReadOnlyList<SpineIndexSlot>? indexes = null)
    {
        XsToken tok = tokens[k];
        if (!tok.IsWord || tok.Text is not ("get" or "has" or "at" or "set" or "count" or "relations") || k + 4 >= tokens.Count
            || (k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->")))
            || !tokens[k + 1].Is("<") || !tokens[k + 2].IsWord || !tokens[k + 3].Is(">") || !tokens[k + 4].Is("("))
            return null;
        string kind = tokens[k + 2].Text;
        if (relations is not null && relations.Contains(kind))
            return SpineRelationOps.Accessor(tok.Text, kind);
        if (tok.Text is "count" or "relations")
            return null;
        if (components.Contains(kind))
        {
            bool indexed = tok.Text == "at" && indexes is not null && indexes.Any(slot => slot.ComponentKind >= 0 && slot.Name == kind);
            return indexed ? $"_spineAtWrite_{kind}" : $"_spine{char.ToUpperInvariant(tok.Text[0])}{tok.Text[1..]}_{kind}";
        }
        if (tags.Contains(kind))
            return tok.Text == "has" ? $"_spineHas_{kind}"
                : throw new XsError(label ?? "<spine>", SpineLines.At(tok, startLine), $"{tok.Text}<{kind}>: {kind} is a tag, which holds no value; only has<{kind}>(e) takes it");
        return null;
    }

    /// <summary>An expression (a count, a <c>when</c>) lowered against the plan's names.</summary>
    public static string LowerExpression(string expression, SpineNames names,
        IReadOnlyList<SpineComponentSlot>? components = null, IReadOnlyList<SpineTagBit>? tags = null,
        IReadOnlyList<SpineIndexSlot>? indexes = null) =>
        Lower(expression, components ?? [], tags ?? [], isFragment: false, names: names, indexes: indexes).Trim();

    /// <summary><c>rows.count</c> for an inbox, <c>system.list</c> for another system's list; null for anything else.</summary>
    private static string? Named(SpineNames names, string left, string right)
    {
        if (right == "count" && names.Inboxes.Contains(left))
            return $"_spineCount_{left}()";
        string list = $"{left}__{right}";
        return names.Lists.Contains(list) ? $"_spineList_{list}()" : null;
    }

    /// <summary>Positional <c>Comp(a, b)</c>, named <c>Comp(field: val, ...)</c>, and <c>Comp(= value)</c>, a whole one copied.</summary>
    internal static string LowerStructInit(string typeName, string args)
    {
        if (string.IsNullOrWhiteSpace(args))
            return $"{typeName} _av = ({typeName})0;";
        if (args.StartsWith('='))
            return $"{typeName} _av {args};";

        List<string> parts = SplitTopLevelCommas(args);
        bool hasNamed = parts.Any(p => FindTopLevelColon(p) >= 0);
        if (!hasNamed)
            return typeName == DynamicMesh.Name
                ? $"{typeName} _av = {DynamicMesh.Make}({args});"
                : $"{typeName} _av = {{ {args} }};";

        var sb = new StringBuilder();
        sb.Append($"{typeName} _av = ({typeName})0;");
        foreach (string part in parts)
        {
            int colon = FindTopLevelColon(part);
            if (colon > 0)
            {
                string field = part[..colon].Trim();
                string val = part[(colon + 1)..].Trim();
                sb.Append($" _av.{field} = {val};");
            }
        }
        return sb.ToString();
    }

    private static List<string> SplitTopLevelCommas(string s)
    {
        List<string> result = [];
        int depth = 0, start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
            else if (c == ',' && depth == 0)
            {
                result.Add(s[start..i].Trim());
                start = i + 1;
            }
        }
        if (start < s.Length)
            result.Add(s[start..].Trim());
        return result;
    }

    private static int FindTopLevelColon(string s)
    {
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
            else if (c == ':' && depth == 0 && (i + 1 >= s.Length || s[i + 1] != ':'))
                return i;
        }
        return -1;
    }

    private static bool TryFindTopLevel(List<XsToken> tokens, int from, string keyword, string endWord, out int keyIdx, out int endIdx)
    {
        keyIdx = -1;
        endIdx = -1;
        int depth = 0;
        for (int i = from; i < tokens.Count; i++)
        {
            XsToken t = tokens[i];
            if (depth == 0)
            {
                if (keyIdx < 0 && t.Is(keyword)) keyIdx = i;
                else if (t.Is(endWord)) { endIdx = i; return keyIdx >= 0; }
            }
            depth += t.Is("(") || t.Is("[") || t.Is("{") ? 1 : t.Is(")") || t.Is("]") || t.Is("}") ? -1 : 0;
        }
        return false;
    }

    private static int FindStop(List<XsToken> tokens, int from, string stop)
    {
        int depth = 0;
        for (int i = from; i < tokens.Count; i++)
        {
            XsToken t = tokens[i];
            if (depth == 0 && t.Is(stop))
                return i;
            depth += t.Is("(") || t.Is("[") || t.Is("{") ? 1 : t.Is(")") || t.Is("]") || t.Is("}") ? -1 : 0;
        }
        return tokens.Count;
    }

    private static int FindMatchingParen(List<XsToken> tokens, int openIdx)
    {
        int depth = 0;
        for (int i = openIdx; i < tokens.Count; i++)
        {
            if (tokens[i].Is("(")) depth++;
            else if (tokens[i].Is(")"))
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return tokens.Count;
    }

    private static void AppendGap(StringBuilder sb, string text, ref int pos, int until)
    {
        if (until > pos)
            sb.Append(text.AsSpan(pos, until - pos));
        pos = until;
    }
}
