using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Lowers <c>emit Event(field: value, …);</c> in a Doll 1 system body: builds the row (fields not given are zero) and
/// hands it to the event's emit helper with the running system's index, thread and per-thread emit number; a stream nothing
/// consumes is dropped, or skipped as it runs when the event is the engine's (whose code is the same in every game). <c>emit</c> anywhere else is a compile error naming where it belongs.
/// </summary>
internal static class SpineEventEmit
{
    public static bool TryLower(IReadOnlyList<XsToken> tokens, int k, string body, IReadOnlyList<SpineEventSlot>? events,
        out string lowered, out int end)
    {
        lowered = "";
        end = k;
        if (tokens[k].Text != "emit" || k + 2 >= tokens.Count || !tokens[k + 1].IsWord || !tokens[k + 2].Is("("))
            return false;
        string name = tokens[k + 1].Text;
        if (events is null)
            throw new XsError("<spine>", tokens[k].Line,
                $"emit {name}: emit writes an event, which only a Doll 1 compute system can do (not a fragment, geometry or corner system)");
        SpineEventSlot slot = events.FirstOrDefault(evt => evt.Name == name)
            ?? throw new XsError("<spine>", tokens[k].Line, $"emit {name}: {name} isn't a declared event");
        int close = Closing(tokens, k + 2);
        if (close >= tokens.Count)
            throw new XsError("<spine>", tokens[k].Line, $"emit {name}(: this '(' is never closed");
        int semi = close + 1 < tokens.Count && tokens[close + 1].Is(";") ? close + 1 : Stop(tokens, close + 1, ";");
        if (semi >= tokens.Count)
            throw new XsError("<spine>", tokens[k].Line, $"emit {name}(…); ends with a ';'");
        if (slot.Emitted)
        {
            string inner = body[tokens[k + 2].End..tokens[close].Start].Trim();
            string init = SpineStructInit.Lower(name, inner);
            string emit = $"{{ {init} {SpineEvents.EmitFn(name)}(_av, _spineEmitStep, _spineEmitThread, _spineEmits++); }}";
            // In braces: an `else` after the emit is the author's `if`'s, not this one's.
            lowered = slot.IsEngine ? $"{{ if ({SpineEvents.Heard(name)} != 0u) {emit} }}" : emit;
        }
        else
        {
            // Nothing reads the event. Still a statement: it may be all an if or a for holds.
            lowered = $"{{ /* emit {name} */ }}";
        }
        end = semi;
        return true;
    }

    private static int Closing(IReadOnlyList<XsToken> tokens, int open)
    {
        int depth = 0;
        for (int k = open; k < tokens.Count; k++)
        {
            if (tokens[k].Is("("))
                depth++;
            else if (tokens[k].Is(")") && --depth == 0)
                return k;
        }
        return tokens.Count;
    }

    private static int Stop(IReadOnlyList<XsToken> tokens, int from, string stop)
    {
        int depth = 0;
        for (int k = from; k < tokens.Count; k++)
        {
            if (depth == 0 && tokens[k].Is(stop))
                return k;
            depth += tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{") ? 1 : tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}") ? -1 : 0;
        }
        return tokens.Count;
    }
}
