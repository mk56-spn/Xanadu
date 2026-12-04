using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>IDE-level actions a <see cref="SlangEditorHost"/> delegates back to its group and session.</summary>
internal readonly record struct SlangIdeActions(
    Action? Save = null,
    Func<TextBuffer, bool>? GoElsewhere = null,
    Action? BeforeJump = null,
    Func<bool, bool>? NextProblem = null,
    Func<int, bool>? SwitchTab = null,
    Func<bool>? CloseTab = null,
    Func<int, bool>? Navigate = null,
    Func<TextBuffer, bool>? ShowUsages = null,
    Action<UsageEntry>? JumpToUsage = null);

/// <summary>
/// Rider's Ctrl+Alt+Left / Ctrl+Alt+Right (Navigate Back / Forward) and F2 / Shift+F2 (Next / Previous Problem)
/// across a shader session's tabs.
/// </summary>
internal sealed class NavigationHistory
{
    private const int Cap = 64;

    public readonly record struct Spot(Entity Text, int Line, int Column);

    private readonly List<Spot> _back = [];
    private readonly List<Spot> _forward = [];

    /// <summary>Records where the caret was before a jump; clears forward history.</summary>
    public void Push(Entity tab, int line, int column)
    {
        var spot = new Spot(tab, line, column);
        if (_back.Count > 0 && _back[^1] == spot)
            return;
        _back.Add(spot);
        if (_back.Count > Cap)
            _back.RemoveAt(0);
        _forward.Clear();
    }

    /// <summary>Steps back or forward (<paramref name="delta"/> &lt; 0 for back, &gt; 0 for forward).</summary>
    public Spot? Step(int delta, Entity current, int line, int column)
    {
        List<Spot> from = delta < 0 ? _back : _forward;
        List<Spot> to = delta < 0 ? _forward : _back;
        if (from.Count == 0)
            return null;
        Spot target = from[^1];
        from.RemoveAt(from.Count - 1);
        var here = new Spot(current, line, column);
        if (to.Count == 0 || to[^1] != here)
            to.Add(here);
        return target;
    }

    /// <summary>Removes entries for a file that left the stack.</summary>
    public void Drop(Entity gone)
    {
        _back.RemoveAll(s => s.Text == gone);
        _forward.RemoveAll(s => s.Text == gone);
    }

    public void Clear()
    {
        _back.Clear();
        _forward.Clear();
    }

    /// <summary>
    /// Finds the next (or previous) problem to jump to for F2 / Shift+F2: prefers errors over warnings
    /// when any exist in the current file, wraps around, and falls back to other files in the stack.
    /// </summary>
    public static (Entity Text, int Line, int Column)? NextProblem(
        IReadOnlyList<SlangProblem> problems, IReadOnlyList<Entity> tabs, Entity current, int line, int column, bool backward)
    {
        var inFile = new List<(Entity Text, int Line, int Column, bool Warning)>();
        var elsewhere = new List<(Entity Text, int Line, int Column, bool Warning)>();
        for (int i = 0; i < problems.Count && i < tabs.Count; i++)
        {
            if (tabs[i] is not { IsNull: false } tab || problems[i].Line <= 0)
                continue;
            var entry = (tab, problems[i].Line - 1, Math.Max(0, problems[i].Column - 1), problems[i].Severity == SlangSeverity.Warning);
            if (tab == current)
                inFile.Add(entry);
            else
                elsewhere.Add(entry);
        }

        List<(Entity Text, int Line, int Column, bool Warning)> pool = inFile.Count > 0 ? inFile : elsewhere;
        if (pool.Count == 0)
            return null;
        if (pool.Exists(p => !p.Warning))
            pool = pool.FindAll(p => !p.Warning);

        pool.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));
        if (inFile.Count == 0)
        {
            var pick = backward ? pool[^1] : pool[0];
            return (pick.Text, pick.Line, pick.Column);
        }

        if (!backward)
        {
            foreach (var p in pool)
            {
                if (p.Line > line || (p.Line == line && p.Column > column))
                    return (p.Text, p.Line, p.Column);
            }

            return (pool[0].Text, pool[0].Line, pool[0].Column);
        }

        for (int i = pool.Count - 1; i >= 0; i--)
        {
            var p = pool[i];
            if (p.Line < line || (p.Line == line && p.Column < column))
                return (p.Text, p.Line, p.Column);
        }

        return (pool[^1].Text, pool[^1].Line, pool[^1].Column);
    }
}
