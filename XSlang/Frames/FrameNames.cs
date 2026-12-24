using System.Text;

namespace XSlang.Frames;

/// <summary>
/// Names two modules both declare (Docs/xslang/frame-lists.md §5.1). The back end has one space of names, so before a
/// program is lowered each such name is written apart in its modules' texts, as packages' are
/// (<see cref="PackageManifests.Mangle"/>), and everything that shows a name shows the author's (<see cref="SpineIr.Names"/>),
/// with its module's before it. A name one module declares stays as written. No line moves.
///
/// The engine's text comes out the same whatever game it is in, so that its programs are compiled once: every name its
/// modules declare is written apart, and so is a game's name the engine's text has too, even as a variable.
/// </summary>
internal sealed class FrameNames
{
    /// <summary>One declaration a module makes at its top level.</summary>
    private sealed record Declared(string Name, FrameModule Module, Item Item, bool Exported);

    private readonly Dictionary<(string Module, string Name), Declared> _declared = [];
    private readonly Dictionary<string, List<Declared>> _clashes = new(StringComparer.Ordinal);
    private readonly HashSet<Declared> _apart = [];
    /// <summary>The names to look at: those that clash and those written apart.</summary>
    private readonly HashSet<string> _names;
    private readonly FrameProgram _program;

    /// <summary>What a <c>string</c> declaration's byte count is named after it (<see cref="StringLowering"/>).</summary>
    private const string LengthSuffix = "Length";

    private FrameNames(FrameProgram program)
    {
        _program = program;
        foreach (FrameModule module in program.Modules)
            foreach (Item item in module.File.Items.Where(Lowered))
            {
                foreach (string name in FrameScopes.Names(item, module.File))
                    Declare(name, module, item);
                if (item is StringItem text)
                    Declare(text.Name + LengthSuffix, module, item);
            }

        HashSet<string> engine = [.. program.Modules.Where(m => EngineModules.Has(m.Name)).SelectMany(m => m.File.Tokens).Where(t => t.IsWord).Select(t => t.Text)];
        foreach (IGrouping<string, Declared> same in _declared.Values.GroupBy(d => d.Name))
        {
            if (same.Count() > 1)
                _clashes[same.Key] = [.. same];
            _apart.UnionWith(same.Where(d => same.Count() > 1 || !HostFinds(d.Item) && !Made(d.Module) && (EngineModules.Has(d.Module.Name) || engine.Contains(d.Name))));
        }
        // A string written apart takes its byte count with it, though nothing else is named so.
        foreach (Declared text in _apart.Where(d => d.Item is StringItem s && s.Name == d.Name).ToList())
            _apart.Add(_declared[(text.Module.Name, text.Name + LengthSuffix)]);
        _names = [.. _clashes.Keys, .. _apart.Select(d => d.Name)];
    }

    /// <summary>Whether a module is one the compiler makes (the game's clock, its states): any code names what is in it, with no <c>using</c>.</summary>
    private static bool Made(FrameModule module) => module.Name is FrameClock.Module or FrameStates.Module;

    private static bool HostFinds(Item item) => item is InboxItem or OutboxItem or UniformItem or DeliveryItem or RequestItem;

    private void Declare(string name, FrameModule module, Item item) => _declared.TryAdd((module.Name, name), new Declared(name, module, item, item.Exported));

    /// <summary>Whether an item's name reaches the back end: a list is written out and a system's every call has a name of its own.</summary>
    private bool Lowered(Item item) => item is not (ModuleItem or ImportItem)
        && (item is not FunctionItem || _program.Functions.FirstOrDefault(f => f.Item == item) is { Role: FunctionRole.Look or FunctionRole.Geometry or FunctionRole.Helper });

    /// <summary>
    /// What the host finds by its name is declared once. A bare name two of the modules used without an alias make public
    /// says neither.
    /// </summary>
    public static void Check(FrameProgram program)
    {
        var names = new FrameNames(program);
        foreach (List<Declared> same in names._clashes.Values)
            foreach (Declared d in same.Where(d => HostFinds(d.Item)))
                program.Problem(d.Module, d.Item.Line, $"{d.Name} is declared in {Others(same, d)} too, and the host finds it by its name: call one something else");
        foreach (FrameModule module in program.Modules)
            foreach ((Token token, List<Declared> found) in names.Uses(module))
                if (found.Count > 1)
                    program.Problem(module, token.Line, $"{token.Text} is public in {string.Join(" and ", found.Select(d => d.Module.Name))}: use one 'as' an alias and name it through that");
    }

    private static string Others(List<Declared> same, Declared but) => string.Join(" and ", same.Where(d => d != but).Select(d => d.Module.Name));

    /// <summary>The program's files with every name that must be written apart, and what each written name stands for; none when there are none.</summary>
    public static (List<(string Label, string Text)> Files, IReadOnlyDictionary<string, PackageNameRef> Names) Apart(
        FrameProgram program, IEnumerable<(string Label, string Text)> files)
    {
        var names = new FrameNames(program);
        Dictionary<string, PackageNameRef> shown = new(StringComparer.Ordinal);
        foreach (Declared d in names._apart)
            shown[Written(d)] = new PackageNameRef(d.Name, d.Module.Name, d.Module.Name, d.Item.GetType().Name);
        return (shown.Count == 0 ? [.. files] : [.. files.Select(f => (f.Label, names.Rewritten(program.Modules.First(m => m.File.Label == f.Label), f.Text)))], shown);
    }

    private static string Written(Declared d) => PackageManifests.Mangle(d.Module.Name, d.Name);

    private string Rewritten(FrameModule module, string text)
    {
        var sb = new StringBuilder(text.Length);
        int at = 0;
        foreach ((Token token, List<Declared> found) in Uses(module))
        {
            if (!_apart.Contains(found[0]))
                continue;
            sb.Append(text, at, token.Start - at).Append(Written(found[0]));
            at = token.End;
        }

        return sb.Append(text, at, text.Length - at).ToString();
    }

    /// <summary>Every place a module names one of <see cref="_names"/>, declarations included, in order, with what it can mean.</summary>
    private IEnumerable<(Token Token, List<Declared> Found)> Uses(FrameModule module)
    {
        if (_names.Count == 0)
            yield break;
        IReadOnlyList<Token> tokens = module.File.Tokens;
        int k = 0;
        foreach (Item item in module.File.Items.OrderBy(i => i.At.Start))
        {
            while (k < tokens.Count && tokens[k].Start < item.At.Start)
                k++;
            int from = k;
            while (k < tokens.Count && tokens[k].End <= item.At.End)
                k++;
            if (item is ModuleItem or ImportItem)
                continue;
            var scope = new FrameScopes(tokens, item, module.File, from, k);
            for (int t = from; t < k; t++)
                if (tokens[t].IsWord && _names.Contains(tokens[t].Text) && Meant(module, tokens, t, scope) is { Count: > 0 } found)
                    yield return (tokens[t], found);
        }
    }

    /// <summary>What the word at <paramref name="k"/> can mean: its alias's, else its own module's, else what the modules it uses have (their public ones first).</summary>
    private List<Declared> Meant(FrameModule module, IReadOnlyList<Token> tokens, int k, FrameScopes scope)
    {
        string name = tokens[k].Text;
        if (k > 1 && tokens[k - 1].Is(".") && FrameAliases.At(module, tokens, k - 2))
            return _declared.TryGetValue((module.Aliases[tokens[k - 2].Text], name), out Declared? aliased) ? [aliased] : [];
        // A setting's name (`rows: 2`) is the setting, whatever else has that name.
        if (k > 0 && k + 1 < tokens.Count && tokens[k + 1].Is(":") && (tokens[k - 1].Is("{") || tokens[k - 1].Is("(") || tokens[k - 1].Is(",")))
            return [];
        if (k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->")) || FrameAliases.At(module, tokens, k) || scope.Local(k))
            return [];
        if (_declared.TryGetValue((module.Name, name), out Declared? own))
            return [own];
        Declared[] open = [.. module.Open.Select(m => _declared.GetValueOrDefault((m, name))).OfType<Declared>()];
        Declared[] shown = [.. open.Where(d => d.Exported)];
        return shown.Length > 0 ? [.. shown] : [.. open.Take(1)];
    }
}
