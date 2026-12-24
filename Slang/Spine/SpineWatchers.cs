using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Systems that run only over what was written since they last ran (<c>[Changed]</c>), and rows that are off (Docs/xslang/frame-lists.md §7.9).
/// The world counts the runs of its watchers. A write notes the count on its row; a watcher's test, in the list before it, lets it run when one of its
/// components was written since, and moves the count on; its threads leave rows whose notes are older than its last run.
/// </summary>
internal static partial class SpineWatchers
{
    /// <summary>The link constant of a watching system's place in the world's header.</summary>
    private static string Place(SpineDoll1System sys) => $"_spineWatcher_{sys.Name}";

    /// <summary>The notes' and the watchers' places, each owned by the unit whose code names it.</summary>
    public static void Link(SpineLink link, SpineIr ir, SpineSlots slots, SpineOwners owners, SpineRowNotes notes)
    {
        foreach (SpineComponentSlot c in slots.Components)
        {
            if (c.Watched)
                link.Uint(owners.Component(c.Name), SpineRowNotes.WrittenName(c.Name), notes.Written(c.Kind));
            if (c.CanSwitch)
                link.Uint(owners.Component(c.Name), SpineRowNotes.OffName(c.Name), notes.Off(c.Kind));
        }
        foreach (SpineTagBit t in slots.Tags.Where(t => t.CanSwitch))
            link.Uint(owners.Tag(t.Name), SpineRowNotes.OffName(t.Name), notes.Off(t.Kind));
        foreach (SpineDoll1System sys in ir.Doll1Systems.Where(s => s.Watcher is not null))
            link.Uint(owners.System(sys.Name), Place(sys), sys.Watcher!.Value);
    }

    /// <summary>In the plan module, each watcher's test: whether anything it watches was written since it last ran, and then that it runs now.</summary>
    public static string Due(SpineIr ir, SpineRowNotes notes, SpineSlots slots)
    {
        var sb = new StringBuilder();
        foreach (SpineDoll1System sys in ir.Doll1Systems.Where(s => s.Watcher is not null).DistinctBy(s => s.Watcher))
        {
            IEnumerable<int> watched = sys.Watches.Select(name => notes.Written(slots.Components.First(c => c.Name == name).Kind));
            sb.AppendLine($$"""
                bool _spineChangedDue_{{sys.Watcher}}()
                {
                    SpineWorldMeta* w = _spineWorld();
                    uint ran = w->watcherRan[{{sys.Watcher}}];
                    if (!({{string.Join(" || ", watched.Select(n => $"w->noteWritten[{n}] >= ran"))}})) return false;
                    w->watcherBefore[{{sys.Watcher}}] = ran;
                    w->changeRuns++;
                    w->watcherRan[{{sys.Watcher}}] = w->changeRuns;
                    return true;
                }
                """);
        }
        return sb.ToString();
    }

    /// <summary>What an entity system asks of a row before it loads any of it.</summary>
    /// <param name="place">Its archetype and row, as code.</param>
    public static string Enter(SpineDoll1System sys, EntityDomain domain, SpineSlots slots, SpineIr ir, string arch = "_arch", string row = "_row")
    {
        var sb = new StringBuilder();
        if (ir.SwitchesEntities)
            sb.AppendLine($"    if (_spineOffAt({arch}, {row}, 0u)) return;");
        foreach (string name in domain.Columns.Where(c => c.Access != Access.Out).Select(c => c.Type).Concat(domain.With).Distinct())
            if (CanSwitch(slots, name))
                sb.AppendLine($"    if (*_spineNoteAt({arch}, {row}, {SpineRowNotes.OffName(name)}) != 0u) return;");
        foreach (string name in domain.Without.Distinct())
            if (CanSwitch(slots, name))
                sb.AppendLine($"    if (_spineArchHas({arch}, {SpineLink.Kind(slots, name)}) && *_spineNoteAt({arch}, {row}, {SpineRowNotes.OffName(name)}) == 0u) return;");
        if (sys.Watcher is not null)
        {
            string last = sys.Watches.Select(name => $"*_spineNoteAt({arch}, {row}, {SpineRowNotes.WrittenName(name)})").Aggregate((a, b) => $"max({a}, {b})");
            sb.AppendLine($"    if ({last} < _spineWorld()->watcherBefore[{Place(sys)}]) return;");
        }
        // In every program, watched or not: an engine step is the same code in a game that watches, and what nobody reads is compiled away.
        sb.AppendLine($"    _spineOwnRun = {(sys.Watcher is null ? 0 : 1)}u;");
        return sb.ToString();
    }

    /// <summary>Whether a component or a tag can be off, so that lacking it isn't the only way to be without it.</summary>
    public static bool CanSwitch(SpineSlots slots, string name) =>
        slots.Components.Any(c => c.Name == name && c.CanSwitch) || slots.Tags.Any(t => t.Name == name && t.CanSwitch);

    private static readonly string[] Assigning = ["=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", "++", "--"];

    [GeneratedRegex(@"\b(\w+)\s*\([^(){};]*\b(?:inout|out|ref)\b")]
    private static partial Regex Changer();

    /// <summary>The names of the helpers in <paramref name="text"/> that write something they are handed.</summary>
    public static IEnumerable<string> Changers(string text) => Changer().Matches(text).Select(m => m.Groups[1].Value);

    /// <summary>
    /// Whether <c>at&lt;T&gt;(e)</c> at <paramref name="k"/> is written through: it is assigned to, or handed to a function that writes what it is
    /// given. A pointer kept is not followed, and counts as one that is written through.
    /// </summary>
    public static bool Written(List<XsToken> tokens, int k, HashSet<string>? writers)
    {
        int close = Closed(tokens, k + 4), from = k, after = close + 1;
        bool whole = from > 0 && tokens[from - 1].Is("*") && (from < 2 || !tokens[from - 2].IsWord && !tokens[from - 2].Is(")") && !tokens[from - 2].Is("]"));
        if (whole)
        {
            from--;
            if (from > 0 && tokens[from - 1].Is("(") && after < tokens.Count && tokens[after].Is(")") && (from < 2 || !tokens[from - 2].IsWord))
                (from, after) = (from - 1, after + 1);
        }
        bool named = whole;
        while (after < tokens.Count)
        {
            if (tokens[after].Is(".") || tokens[after].Is("->")) (after, named) = (after + 2, true);
            else if (tokens[after].Is("[")) (after, named) = (Closed(tokens, after) + 1, true);
            else break;
        }
        if (!named)
            return true;
        if (from > 0 && (tokens[from - 1].Is("++") || tokens[from - 1].Is("--") || tokens[from - 1].Is("&")))
            return true;
        if (after < tokens.Count && System.Array.Exists(Assigning, op => tokens[after].Is(op)))
            return true;
        bool alone = from > 0 && (tokens[from - 1].Is("(") || tokens[from - 1].Is(",")) && after < tokens.Count && (tokens[after].Is(",") || tokens[after].Is(")"));
        return alone && Callee(tokens, from - 1) is { } callee && (callee.StartsWith("Interlocked", System.StringComparison.Ordinal) || writers?.Contains(callee) == true);
    }

    /// <summary>The name before the parenthesis that is open at <paramref name="k"/>; null when it is no call.</summary>
    private static string? Callee(List<XsToken> tokens, int k)
    {
        int depth = 0;
        for (; k > 0; k--)
        {
            if (tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}")) depth++;
            else if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{"))
            {
                if (depth == 0)
                    return tokens[k].Is("(") && tokens[k - 1].IsWord ? tokens[k - 1].Text : null;
                depth--;
            }
        }
        return null;
    }

    private static int Closed(List<XsToken> tokens, int open)
    {
        int depth = 0;
        for (int k = open; k < tokens.Count; k++)
        {
            depth += tokens[k].Is("(") || tokens[k].Is("[") ? 1 : tokens[k].Is(")") || tokens[k].Is("]") ? -1 : 0;
            if (depth == 0)
                return k;
        }
        return tokens.Count - 1;
    }
}
