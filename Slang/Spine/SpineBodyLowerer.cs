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
        HashSet<string> tags,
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

        IReadOnlySet<string> words = names?.Words ?? [];
        var sb = new StringBuilder(body.Length + 128);
        int pos = 0;
        int mergeSlot = 0;
        // A statement's arguments are code of their own: what they look up is lowered in what the statement became.
        string Inside(string lowered) => Lower(lowered, components, tags, isFragment, isMeshlet, meshPartName, names, events, indexes, label, startLine);

        int Put(XsToken from, string lowered, int last)
        {
            AppendGap(sb, body, ref pos, from.Start);
            sb.Append(lowered);
            pos = tokens[last].End;
            return last;
        }

        for (int k = 0; k < tokens.Count; k++)
        {
            XsToken tok = tokens[k];
            if (SpineSpawnRun.TryLower(tokens, k, body, compNames, tags, words, out string spawns, out int spawnsEnd))
            {
                k = Put(tok, Inside(spawns), spawnsEnd);
                continue;
            }

            bool afterDot = k > 0 && tokens[k - 1].Is(".");
            if (afterDot || !tok.IsWord)
                continue;

            if ((Accessor(tokens, k, compNames, tags, names?.Relations, label, startLine, indexes, components, names?.Changers) ?? SpineIndexLookup.Accessor(tokens, k, indexes, components)) is { } accessor)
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
            else if (names is not null && TrySingleSlot(tokens, k, body, names, Inside, out string slotted, out int slotEnd))
            {
                AppendGap(sb, body, ref pos, tok.Start);
                sb.Append(slotted);
                pos = tokens[slotEnd].End;
                k = slotEnd;
            }
            else if (SpineEventEmit.TryLower(tokens, k, body, events, out string emitted, out int emitEnd))
                k = Put(tok, Inside(emitted), emitEnd);
            else if (names is not null && SpineRelationOps.TryLower(tokens, k, body, names.Relations, events is not null, out string related, out int relatedEnd))
                k = Put(tok, Inside(related), relatedEnd);
            else if (SpineTree.TryLowerRun(tokens, k, body, out string run, out int runEnd))
                k = Put(tok, Inside(run), runEnd);
            else if (SpineTree.TryLower(tokens, k, body, out string tree, out int treeEnd))
                k = Put(tok, Inside(tree), treeEnd);
            else if (SpineFirstParts.TryLower(tokens, k, body, tags, words, indexes, out string firstParts, out int partsEnd))
                k = Put(tok, Inside(firstParts), partsEnd);
            else if (tok.Text == "spawn" && SpineWholeSpawn.TryLower(tokens, k, body, compNames, tags, out string whole, out int wholeEnd))
                k = Put(tok, Inside(whole), wholeEnd);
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
                sb.Append(Inside(SpineWorldStatements.Add(payload, to, compNames, tags, tok.Line, label, startLine)));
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
                else if (tags.Contains(what))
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
                    List<string> args = SpineStructInit.SplitTopLevelCommas(argText);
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
    /// Only the component accessors in <paramref name="text"/> lowered (<c>get/has/at/set&lt;T&gt;(e)</c>) and inboxes' counts, for
    /// helper functions: they read and write as system bodies do, but carry no statements of their own to lower.
    /// </summary>
    public static string LowerAccessors(string text, IReadOnlyList<SpineComponentSlot> components, HashSet<string> tags,
        SpineNames names, IReadOnlyList<SpineIndexSlot> indexes, string? label, int startLine)
    {
        if (!text.Contains('<') && !text.Contains("count") && !text.Contains("rows") && !text.Contains("slot") && !text.Contains("ensure")
            && !text.Contains("none") && !text.Contains("frameArena"))
            return text;
        List<XsToken> tokens = Lexer.Read(text, "<spine-helper>");
        var compNames = new HashSet<string>(components.Select(c => c.Name), StringComparer.Ordinal);
        var sb = new StringBuilder(text.Length + 64);
        int pos = 0;
        string Inside(string lowered) => LowerAccessors(lowered, components, tags, names, indexes, label, startLine);
        for (int k = 0; k < tokens.Count; k++)
        {
            if (tokens[k].Text == "is" && k + 1 < tokens.Count && tokens[k + 1].Is("none"))
            {
                AppendGap(sb, text, ref pos, tokens[k].Start); sb.Append(".id == 0xFFFFFFFFu"); pos = tokens[++k].End; continue;
            }
            if (tokens[k].Text == "frameArena" && k + 2 < tokens.Count && tokens[k + 1].Is(".") && tokens[k + 2].Is("alloc"))
            {
                AppendGap(sb, text, ref pos, tokens[k].Start); sb.Append("_spineArenaAlloc"); pos = tokens[k += 2].End; continue;
            }
            if (k + 2 < tokens.Count && tokens[k].IsWord && tokens[k + 1].Is(".") && (k == 0 || !tokens[k - 1].Is(".")) && Named(names, tokens[k].Text, tokens[k + 2].Text) is { } named)
            {
                AppendGap(sb, text, ref pos, tokens[k].Start);
                sb.Append(named);
                pos = tokens[k += 2].End;
                continue;
            }
            if ((k == 0 || !tokens[k - 1].Is(".")) && TrySingleSlot(tokens, k, text, names, Inside, out string slotted, out int slotEnd))
            {
                AppendGap(sb, text, ref pos, tokens[k].Start);
                sb.Append(slotted);
                pos = tokens[k = slotEnd].End;
                continue;
            }
            if ((Accessor(tokens, k, compNames, tags, names.Relations, label, startLine, indexes, components, names.Changers) ?? SpineIndexLookup.Accessor(tokens, k, indexes, components)) is not { } accessor)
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
        string? label = null, int startLine = 0, IReadOnlyList<SpineIndexSlot>? indexes = null, IReadOnlyList<SpineComponentSlot>? slotted = null, HashSet<string>? writers = null)
    {
        XsToken tok = tokens[k];
        if (!tok.IsWord || tok.Text is not ("get" or "has" or "at" or "set" or "count" or "relations" or "switchOff" or "switchOn" or "isOff") || k + 4 >= tokens.Count
            || (k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->")))
            || !tokens[k + 1].Is("<") || !tokens[k + 2].IsWord || !tokens[k + 3].Is(">") || !tokens[k + 4].Is("("))
            return null;
        string kind = tokens[k + 2].Text;
        if (relations is not null && relations.Contains(kind))
            return SpineRelationOps.Accessor(tok.Text, kind);
        if (tok.Text is "count" or "relations")
            return null;
        if (tok.Text is "switchOff" or "switchOn" or "isOff")
            return $"_spine{char.ToUpperInvariant(tok.Text[0])}{tok.Text[1..]}_{kind}";
        if (components.Contains(kind))
        {
            if (tok.Text == "at" && slotted?.FirstOrDefault(c => c.Name == kind) is { Watched: true } && SpineWatchers.Written(tokens, k, writers))
                return $"_spineChange_{kind}";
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
        IReadOnlyList<SpineComponentSlot>? components = null, HashSet<string>? tags = null,
        IReadOnlyList<SpineIndexSlot>? indexes = null) =>
        Lower(expression, components ?? [], tags ?? [], isFragment: false, names: names, indexes: indexes).Trim();

    /// <summary><c>rows.count</c> for an inbox, <c>buf.rows</c>/<c>buf.count</c> for a one-slot pool buffer, <c>system.list</c> for another system's list; null for anything else.</summary>
    private static string? Named(SpineNames names, string left, string right)
    {
        if (right == "count" && names.Inboxes.Contains(left))
            return $"_spineCount_{left}()";
        if (names.SingleBuffers.Contains(left))
        {
            if (right == "rows") return $"_spineBufferRows_{left}()";
            if (right == "count") return SpineLink.Cap("bn", left);
        }
        string list = $"{left}__{right}";
        return names.Lists.Contains(list) ? $"_spineList_{list}()" : null;
    }

    /// <summary>Lowers legacy <c>buf.slot(s)</c>, <c>buf.ensure(n)</c> and <c>buf.reserve(n)</c> on a one-slot pool buffer (which is now a pointer property).</summary>
    private static bool TrySingleSlot(List<XsToken> tokens, int k, string text, SpineNames names, Func<string, string> inside, out string lowered, out int endIdx)
    {
        lowered = "";
        endIdx = k;
        if (!tokens[k].IsWord || !names.SingleBuffers.Contains(tokens[k].Text)
            || k + 3 >= tokens.Count || !tokens[k + 1].Is(".") || tokens[k + 2].Text is not ("slot" or "ensure" or "reserve") || !tokens[k + 3].Is("("))
            return false;
        int close = FindMatchingParen(tokens, k + 3);
        if (close >= tokens.Count)
            return false;
        string arg = text[tokens[k + 3].End..tokens[close].Start].Trim();
        if (tokens[k + 2].Text == "ensure")
            lowered = $"_spineBufferEnsure_{tokens[k].Text}({inside(arg)})";
        else if (tokens[k + 2].Text == "reserve")
            lowered = $"_spineBufferReserve_{tokens[k].Text}({inside(arg)})";
        else
            lowered = arg is "0" or "0u" ? $"_spineBuffer_{tokens[k].Text}()"
                : $"(_spineBuffer_{tokens[k].Text}() + uint({inside(arg)}) * _spineBufferRows_{tokens[k].Text}())";
        endIdx = close;
        return true;
    }

    internal static bool TryFindTopLevel(List<XsToken> tokens, int from, string keyword, string endWord, out int keyIdx, out int endIdx)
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

    internal static int FindStop(List<XsToken> tokens, int from, string stop)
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
