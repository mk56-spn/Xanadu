using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>IDE-level actions a <see cref="SlangEditorHost"/> delegates back to its group and session.</summary>
internal readonly record struct SlangIdeActions(
    Action? Save = null,
    Func<TextBuffer, Following, bool>? Follow = null,
    Func<bool, bool>? NextProblem = null,
    Func<int, bool>? SwitchTab = null,
    Func<bool>? CloseTab = null,
    Func<int, bool>? Navigate = null,
    Action<UsageEntry>? JumpToUsage = null);

/// <summary>
/// Rider's Ctrl+Alt+Left / Ctrl+Alt+Right (Navigate Back / Forward) and F2 / Shift+F2 (Next / Previous Problem)
/// across a shader session's tabs.
/// </summary>
internal sealed class NavigationHistory
{
    private const int Cap = 64;

    /// <summary>Where the caret was and how the text was scrolled; by its file (<paramref name="Path"/>) once a module's tab is closed.</summary>
    public readonly record struct Spot(Entity Text, string? Path, int Line, int Column, int Scroll, int FirstColumn);

    private readonly List<Spot> _back = [];
    private readonly List<Spot> _forward = [];

    /// <summary>Records where the caret was before a jump; clears forward history.</summary>
    public void Push(Spot spot)
    {
        _forward.Clear();
        if (_back.Count > 0 && Same(_back[^1], spot))
            return;
        _back.Add(spot);
        if (_back.Count > Cap)
            _back.RemoveAt(0);
    }

    /// <summary>Steps back or forward (<paramref name="delta"/> &lt; 0 for back, &gt; 0 for forward) from <paramref name="here"/>.</summary>
    public Spot? Step(int delta, Spot here)
    {
        List<Spot> from = delta < 0 ? _back : _forward;
        List<Spot> to = delta < 0 ? _forward : _back;
        // A place the caret is still at is no step.
        while (from.Count > 0 && Same(from[^1], here))
            from.RemoveAt(from.Count - 1);
        if (from.Count == 0)
            return null;
        Spot target = from[^1];
        from.RemoveAt(from.Count - 1);
        if (to.Count == 0 || !Same(to[^1], here))
            to.Add(here);
        return target;
    }

    private static bool Same(Spot a, Spot b) => (a.Text, a.Path, a.Line, a.Column) == (b.Text, b.Path, b.Line, b.Column);

    /// <summary>A text goes: a module's places stay, by its file, to open again; the rest are forgotten.</summary>
    public void Drop(Entity gone)
    {
        foreach (List<Spot> spots in (List<Spot>[])[_back, _forward])
        {
            spots.RemoveAll(spot => spot.Text == gone && spot.Path is null);
            for (int k = 0; k < spots.Count; k++)
                spots[k] = spots[k].Text == gone ? spots[k] with { Text = default } : spots[k];
        }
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
