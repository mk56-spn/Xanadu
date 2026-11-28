using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A schedule a library module declares: <c>[Schedule] void sort(uint n, List&lt;uint&gt; keys, …)</c>,
/// a body of pass calls, loops and ifs that a brick's <c>build()</c> calls as if it were written there.
/// </summary>
/// <param name="Body">The body between its braces, as a range of the library's text.</param>
public sealed record LibrarySchedule(string Name, BuildParameter[] Parameters, int Start, (int Start, int End) Body);

/// <summary>
/// A library module that ships passes for BUILD bricks (<c>xanadu.bvh</c>, say): its
/// <c>[Pass]</c> functions, its <c>[Schedule]</c>s and its constants. A brick calls them in
/// <c>build()</c> by the module's last name (<c>bvh.link(n, keys, nodes, parents)</c>), lending its
/// own buffers by name; the library owns no buffer, so two bricks (or two calls) never share one.
/// A library pass is a plain function to Slang: the <c>[Pass]</c> attribute and every
/// <c>[Schedule]</c> are blanked before the module is built (<see cref="Prepared"/>).
/// </summary>
public sealed partial class StackLibrary
{
    private readonly BuildConstants _constants;

    /// <summary>What a brick calls it by: the module's last name, which is also its namespace.</summary>
    public string Name { get; }

    /// <summary>The module's import path (<c>xanadu.bvh</c>).</summary>
    public string Module { get; }

    /// <summary>The module's text, comments blanked: indexes in passes and schedules point into it.</summary>
    public string Code { get; }

    public IReadOnlyList<BuildPass> Passes { get; }

    public IReadOnlyList<LibrarySchedule> Schedules { get; }

    /// <summary>The blocks it declares (<see cref="BlockType"/>): structs that own their lists, declared in a stack to use.</summary>
    public IReadOnlyList<BlockType> Blocks { get; }

    private StackLibrary(string module, string code)
    {
        Module = module;
        Name = module[(module.LastIndexOf('.') + 1)..];
        Code = code;
        _constants = new BuildConstants(code);
        Blocks = BuildBlocks.Read(code, this);
        Passes = BuildPasses.Read(code, _constants.Of, library: true);
        Schedules = ReadSchedules(code);
    }

    /// <summary>A constant of the module, worked out; null when there is none by that name.</summary>
    public BuildValue? Constant(string name) => _constants.Of(name);

    [GeneratedRegex(@"\[\s*Schedule\s*\]\s*(?:public\s+)?void\s+(?<name>\w+)\s*(?:<(?<generics>[^>]*)>)?\s*\((?<params>[^)]*)\)")]
    private static partial Regex ScheduleDeclaration();

    /// <summary>The module read, or null when it declares no pass and no schedule; throws <see cref="BuildProblem"/> when one is written wrong.</summary>
    public static StackLibrary? Of(string module, string source)
    {
        source = SlangArrows.Lowered(source);
        string code = BuildText.Blank(source);
        return Ships(code) ? new StackLibrary(module, code) : null;
    }

    /// <summary>Whether a module's code (comments blanked) has passes, schedules or blocks for graphs.</summary>
    private static bool Ships(string code) =>
        BuildPasses.PassMarker().IsMatch(code) || ScheduleDeclaration().IsMatch(code) || BuildBlocks.BlockDeclaration().IsMatch(code);

    /// <summary>
    /// The module as Slang builds it: every <c>[Pass(…)]</c> attribute and every <c>[Schedule]</c>
    /// function blanked and its blocks made plain structs (<see cref="BuildBlocks.Prepared"/>), lines kept. A module
    /// without any comes back as it was.
    /// </summary>
    public static string Prepared(string source)
    {
        string code = BuildText.Blank(source);
        if (!Ships(code))
            return source;
        if (BuildBlocks.BlockDeclaration().IsMatch(code))
        {
            source = BuildBlocks.Prepared(source, code);
            code = BuildText.Blank(source);
        }
        var spans = new List<(int, int, string)>();
        foreach (Match pass in Regex.Matches(code, @"\[\s*Pass\s*\([^\]]*\)\s*\]"))
            spans.Add((pass.Index, pass.Index + pass.Length, ""));
        foreach (Match schedule in ScheduleDeclaration().Matches(code))
        {
            int close = BuildText.Matching(code, code.IndexOf('{', schedule.Index + schedule.Length));
            if (close > 0)
                spans.Add((schedule.Index, close + 1, ""));
        }

        return BuildText.Replaced(source, spans);
    }

    private static List<LibrarySchedule> ReadSchedules(string code)
    {
        var schedules = new List<LibrarySchedule>();
        foreach (Match match in ScheduleDeclaration().Matches(code))
        {
            string name = match.Groups["name"].Value;
            int open = code.IndexOf('{', match.Index + match.Length);
            int close = BuildText.Matching(code, open);
            if (open < 0 || close < 0)
                throw new BuildProblem(match.Index, $"the schedule {name} needs a body in braces.");
            string[] generics = [.. match.Groups["generics"].Value.Split(',', System.StringSplitOptions.TrimEntries | System.StringSplitOptions.RemoveEmptyEntries)
                .Select(generic => generic.Split(':')[0].Trim())];
            var parameters = new List<BuildParameter>();
            foreach (string declared in match.Groups["params"].Value.Split(',', System.StringSplitOptions.TrimEntries | System.StringSplitOptions.RemoveEmptyEntries))
            {
                string text = Regex.Replace(declared, @"\s+", " ");
                Match buffer = Regex.Match(text, @"^List ?< ?(?<type>[\w:.]+) ?> (?<name>\w+)$");
                Match number = Regex.Match(text, @"^(?<scalar>uint|int|float) (?<name>\w+)$");
                Match pass = Regex.Match(text, @"^pass (?<name>\w+)$");
                Match block = Regex.Match(text, @"^(?<type>[A-Z]\w*) ?(?:< ?(?<holds>[\w:.]+) ?> )?(?<name>\w+)$");
                if (buffer.Success)
                    parameters.Add(new BuildParameter(buffer.Groups["name"].Value, buffer.Groups["type"].Value));
                else if (number.Success)
                    parameters.Add(new BuildParameter(number.Groups["name"].Value, null, number.Groups["scalar"].Value));
                else if (pass.Success)
                    parameters.Add(new BuildParameter(pass.Groups["name"].Value, null, Pass: true));
                else if (block.Success)
                    parameters.Add(new BuildParameter(block.Groups["name"].Value, null, Block: block.Groups["type"].Value,
                        Holds: block.Groups["holds"] is { Success: true } holds && !generics.Contains(holds.Value) ? holds.Value : null));
                else
                    throw new BuildProblem(match.Index, $"a schedule takes numbers, List<T>s, blocks and the caller's passes: {name}(uint n, List<uint> keys, Meshes pool, pass make).");
            }

            schedules.Add(new LibrarySchedule(name, [.. parameters], match.Index, (open + 1, close)));
        }

        return schedules;
    }

    // ---- the shipped library's ------------------------------------------------------

    private static readonly System.Threading.Lock CacheLock = new();
    private static readonly Dictionary<string, (string Text, StackLibrary? Read)> Read = new(System.StringComparer.Ordinal);

    /// <summary>
    /// The library module a brick calls <paramref name="name"/> (the last part of its import path),
    /// read from <see cref="SlangShaders.LibraryPath"/>; null when there is none or it ships no passes.
    /// </summary>
    public static StackLibrary? Named(string name)
    {
        if (SlangShaders.LibraryPath is not { } library || !Directory.Exists(library))
            return null;
        foreach (string file in Directory.EnumerateFiles(library, name + ".slang", SearchOption.AllDirectories).Order(System.StringComparer.Ordinal))
        {
            string module = Path.ChangeExtension(Path.GetRelativePath(library, file), null).Replace(Path.DirectorySeparatorChar, '.');
            string text = File.ReadAllText(file);
            lock (CacheLock)
            {
                if (!Read.TryGetValue(file, out var known) || known.Text != text)
                    Read[file] = known = (text, Of(module, text));
                if (known.Read is not null)
                    return known.Read;
            }
        }

        return null;
    }

    /// <summary>
    /// Every library pass or schedule called <paramref name="name"/> whose first block parameter is a <paramref name="block"/>:
    /// what <c>sparks.blow(wind)</c> calls, from whichever module ships it.
    /// </summary>
    public static List<(StackLibrary Library, BuildPass? Pass, LibrarySchedule? Schedule)> On(string block, string name)
    {
        var found = new List<(StackLibrary, BuildPass?, LibrarySchedule?)>();
        static bool First(BuildParameter[] parameters, string block) => parameters.FirstOrDefault(parameter => parameter.Block is not null)?.Block == block;
        if (SlangShaders.LibraryPath is not { } library || !Directory.Exists(library))
            return found;
        foreach (string file in Directory.EnumerateFiles(library, "*.slang", SearchOption.AllDirectories).Order(System.StringComparer.Ordinal))
        {
            string text = File.ReadAllText(file);
            if (!text.Contains(name, System.StringComparison.Ordinal) || !text.Contains(block, System.StringComparison.Ordinal))
                continue;
            if (Named(Path.GetFileNameWithoutExtension(file)) is not { } module)
                continue;
            found.AddRange(module.Passes.Where(pass => pass.Name == name && First(pass.Parameters, block))
                .Select(pass => (module, (BuildPass?)pass, (LibrarySchedule?)null)));
            found.AddRange(module.Schedules.Where(schedule => schedule.Name == name && First(schedule.Parameters, block))
                .Select(schedule => (module, (BuildPass?)null, (LibrarySchedule?)schedule)));
        }

        return found;
    }

    /// <summary>The block a stack declares by <paramref name="type"/>, from whichever library module ships it; null when none does.</summary>
    public static BlockType? Block(string type)
    {
        if (SlangShaders.LibraryPath is not { } library || !Directory.Exists(library))
            return null;
        foreach (string file in Directory.EnumerateFiles(library, "*.slang", SearchOption.AllDirectories).Order(System.StringComparer.Ordinal))
        {
            string text = File.ReadAllText(file);
            if (!text.Contains(type, System.StringComparison.Ordinal) || !text.Contains("Block", System.StringComparison.Ordinal))
                continue;
            if (Named(Path.GetFileNameWithoutExtension(file))?.Blocks.FirstOrDefault(block => block.Name == type) is { } found)
                return found;
        }

        return null;
    }
}
