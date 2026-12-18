using System;
using System.Collections.Generic;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>The <c>add</c> statements that add a component or a tag to an entity; relations lower before this.</summary>
internal static class SpineWorldStatements
{
    public static string Add(string payload, string entityExpr, HashSet<string> compNames, HashSet<string> tagNames,
        int line, string? label, int startLine)
    {
        int paren = payload.IndexOf('(');
        string head = paren >= 0 ? payload[..paren].Trim() : payload.Trim();
        string inner = paren >= 0 && payload.EndsWith(')') ? payload[(paren + 1)..^1].Trim() : "";
        int at = startLine <= 0 ? line : startLine + line - 1;
        if (tagNames.Contains(head))
        {
            if (paren >= 0)
                throw new XsError(label ?? "<spine>", at, $"add {head}(...): {head} is a tag, which holds no value; write add {head} to e");
            return $"_spineAddTag({entityExpr}, _spineTagBit_{head});";
        }
        if (compNames.Contains(head))
        {
            string init = SpineBodyLowerer.LowerStructInit(head, inner);
            return $"{{ Entity _ae = {entityExpr}; {init} _spineSet_{head}(_ae, _av); }}";
        }
        throw new XsError(label ?? "<spine>", at, $"add {head}: {head} isn't a component, tag or relation of the plan");
    }
}
