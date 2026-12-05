using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Core.Rendering;

namespace Xanadu.Slang;

/// <summary>
/// A pass's parameter after its thread: a number its calls pass (uint, int or float), or (in a library) a buffer or a
/// declared block the call lends it.
/// </summary>
/// <param name="BufferType">The element type of a <c>List&lt;T&gt;</c> parameter; null for a number or a block.</param>
/// <param name="Scalar">A number's type: uint, int or float.</param>
/// <param name="Block">A block parameter's type (<see cref="BlockType"/>, <c>Pool</c> in <c>Pool&lt;T&gt; pool</c>).</param>
/// <param name="Holds">What a block parameter holds when the pass names it (<c>Pool&lt;Spark&gt;</c>); null when any will do
/// (a type parameter of the pass's, <c>Pool&lt;T&gt;</c>) or the block holds nothing of the author's.</param>
/// <param name="Pass">A schedule's <c>pass name</c>: one of the stack's own passes, run where the schedule names it.</param>
public sealed record BuildParameter(string Name, string? BufferType, string Scalar = "uint", string? Block = null, string? Holds = null,
    bool Pass = false)
{
    public bool IsBuffer => BufferType is not null;

    public bool IsNumber => BufferType is null && Block is null && !Pass;
}

/// <summary>The <c>static const</c>s of a brick or library module, worked out on demand.</summary>
internal sealed partial class BuildConstants(string code)
{
    private readonly Dictionary<string, BuildValue?> _known = [];
    private readonly HashSet<string> _working = [];
    private Dictionary<string, string>? _raw;

    [GeneratedRegex(@"\bstatic\s+const\s+(?:uint|int|float|bool|half)\s+(?<decls>[^;]+);")]
    private static partial Regex ConstantDeclaration();

    private Dictionary<string, string> Raw()
    {
        if (_raw is not null)
            return _raw;
        _raw = [];
        foreach (Match match in ConstantDeclaration().Matches(code))
        {
            foreach (string item in BuildText.SplitTop(match.Groups["decls"].Value))
            {
                int eq = item.IndexOf('=');
                if (eq <= 0)
                    continue;
                string key = item[..eq].Trim();
                if (key.Length > 0 && !_raw.ContainsKey(key))
                    _raw[key] = item[(eq + 1)..].Trim();
            }
        }

        return _raw;
    }

    /// <summary>The constant by that name, worked out; null when there is none or it can't be.</summary>
    public BuildValue? Of(string name)
    {
        if (_known.TryGetValue(name, out BuildValue? known))
            return known;
        if (!_working.Add(name))
            return null;
        BuildValue? value = null;
        if (Raw().TryGetValue(name, out string? expression))
        {
            try
            {
                value = BuildExpression.Parse(expression).Evaluate(Of);
            }
            catch (System.FormatException)
            {
            }
        }

        _working.Remove(name);
        _known[name] = value;
        return value;
    }
}

/// <summary>Reads the <c>[Pass]</c> declarations of a library module, and what a plan's counts and sizes are.</summary>
internal static partial class BuildPasses
{
    [GeneratedRegex(@"(?<attribute>\[\s*Pass\s*\((?<args>[^\]]*)\)\s*\])\s*(?:public\s+)?void\s+(?<name>\w+)\s*(?:<(?<generics>[^>]*)>)?\s*\((?<params>[^)]*)\)")]
    private static partial Regex PassDeclaration();


    /// <summary>A <c>[Pass]</c>'s threads a group when it doesn't say.</summary>
    internal const int PassThreads = 64;

    /// <summary>A pixel system's tile.</summary>
    internal static readonly (int Width, int Height) PixelTile = (8, 8);


    [GeneratedRegex(@"\[\s*Pass\s*\(")]
    public static partial Regex PassMarker();




    /// <summary>The most corners, and the most triangles, a mesh draw's workgroup makes.</summary>
    internal const int MostMeshParts = 256;

    /// <summary>The most cells a draw's grid has along a side.</summary>
    internal const int MostCells = 512;


    [GeneratedRegex(@"^List\s*<\s*(?<type>[\w:.]+)\s*>\s+(?<name>\w+)$")]
    private static partial Regex BufferParameter();

    public static BuildExpression ParseAt(string text, int index)
    {
        try
        {
            return BuildExpression.Parse(text);
        }
        catch (System.FormatException problem)
        {
            throw new BuildProblem(index, problem.Message + ".");
        }
    }

    public static BuildValue Evaluate(BuildExpression expression, int index, System.Func<string, BuildValue?> lookup)
    {
        try
        {
            return expression.Evaluate(lookup);
        }
        catch (System.FormatException problem)
        {
            throw new BuildProblem(index, problem.Message + ".");
        }
    }

    /// <summary>
    /// Every pass of a library module's <paramref name="code"/> (comments blanked): after their thread they take
    /// numbers, buffers and blocks, the calls lending them the stack's, and their <c>over:</c> and <c>groups:</c> may
    /// name their own parameters.
    /// </summary>
    public static List<BuildPass> Read(string code, System.Func<string, BuildValue?> constant)
    {
        var passes = new List<BuildPass>();
        var declared = PassDeclaration().Matches(code);
        foreach (Match marker in PassMarker().Matches(code))
            if (!declared.Any(match => match.Index == marker.Index))
                throw new BuildProblem(marker.Index, "write a pass as [Pass(threads, over: n)] void name(uint i) (or groups: g in place of over: n).");

        foreach (Match match in declared)
        {
            string name = match.Groups["name"].Value;
            if (name is "build" or "graph" or "present")
                throw new BuildProblem(match.Index, $"{name} is taken by the schedule; give the pass another name.");
            if (passes.Any(pass => pass.Name == name))
                throw new BuildProblem(match.Index, $"the pass {name} is declared twice.");
            (int threads, BuildExpression? over, BuildExpression? groups, string? overName, string? groupsName) = Shape(name, match.Groups["args"], constant);
            string[] generics = [.. match.Groups["generics"].Value.Split(',', System.StringSplitOptions.TrimEntries | System.StringSplitOptions.RemoveEmptyEntries)
                .Select(generic => generic.Split(':')[0].Trim())];
            BuildParameter[] parameters = Parameters(name, match.Groups["params"], generics);
            passes.Add(new BuildPass(name, threads, over, groups, parameters, match.Index, match.Index + match.Groups["attribute"].Length)
            {
                OverName = overName,
                GroupsName = groupsName,
            });
        }

        return passes;
    }

    private static (int, BuildExpression?, BuildExpression?, string?, string?) Shape(string name, Group args, System.Func<string, BuildValue?> constant)
    {
        string[] parts = BuildText.SplitTop(args.Value);
        BuildExpression? over = null, groups = null;
        string? overName = null, groupsName = null;
        int threads = 0;
        int at = args.Index;
        for (int k = 0; k < parts.Length; at += parts[k].Length + 1, k++)
        {
            string part = parts[k];
            Match named = Regex.Match(part, @"^\s*(\w+)\s*:(.*)$", RegexOptions.Singleline);
            if (k == 0 && !named.Success)
            {
                BuildValue value = Evaluate(ParseAt(part, at), at, constant);
                if (!value.Whole || value.Long < 1 || value.Long > 1024)
                    throw new BuildProblem(at, $"a pass runs 1 to 1024 threads a group; {name} asks for {value}.");
                threads = (int)value.Long;
                continue;
            }

            if (!named.Success || named.Groups[1].Value is not ("over" or "groups"))
                throw new BuildProblem(at, "after the threads (64 when left out), a pass says over: n (a thread each) or groups: g (whole groups).");
            string rhs = named.Groups[2].Value.Trim();
            BuildExpression expression = ParseAt(rhs, at);
            string? bare = Regex.IsMatch(rhs, @"^\w+$") ? rhs : null;
            if (named.Groups[1].Value == "over")
                (over, overName) = (expression, bare);
            else
                (groups, groupsName) = (expression, bare);
        }

        if (threads == 0)
            threads = PassThreads;
        if ((over is null) == (groups is null))
            throw new BuildProblem(args.Index, "a pass says one of over: n (a thread each) or groups: g (whole groups).");
        return (threads, over, groups, overName, groupsName);
    }

    /// <summary>Resolves a bare <c>copies:</c>, <c>over:</c>, or <c>groups:</c> name against <c>[Copies]</c> blocks and <c>uint</c> lists; -1 when CPU-sized.</summary>
    public static int CountBuffer(BuildPass pass, string? name, string what, List<BuildBundle> bundles, List<BuildBuffer> buffers)
    {
        if (name is null)
            return -1;
        if (bundles.Find(bundle => bundle.Name == name) is { } bundle)
            return bundle.CountIn is { } countIn
                ? buffers.FindIndex(buffer => buffer.Name == countIn)
                : throw new BuildProblem(pass.Start, $"{pass.Name} {what} {name}, a {bundle.Type}, which has no count to size by.");
        if (buffers.FindIndex(buffer => buffer.Name == name) is var count and >= 0)
            return buffers[count].Type == "uint"
                ? count
                : throw new BuildProblem(pass.Start, $"{pass.Name} {what} {name}, so it holds uints: its first is the count.");
        return -1;
    }

    private static BuildParameter[] Parameters(string name, Group parameters, string[] generics)
    {
        string[] declared = parameters.Value.Split(',', System.StringSplitOptions.TrimEntries);
        var read = new List<BuildParameter>();
        for (int k = 0; k < declared.Length; k++)
        {
            string text = Regex.Replace(declared[k], @"\s+", " ");
            Match number = Regex.Match(text, @"^(?<scalar>uint|int|float) (?<name>\w+)$");
            Match buffer = BufferParameter().Match(text);
            Match block = Regex.Match(text, @"^(?<type>[A-Z]\w*) ?(?:< ?(?<holds>[\w:.]+) ?> )?(?<name>\w+)$");
            if (k == 0 && text.StartsWith("uint "))
                continue;
            if (k > 0 && buffer.Success)
                read.Add(new BuildParameter(buffer.Groups["name"].Value, buffer.Groups["type"].Value));
            else if (k > 0 && number.Success)
                read.Add(new BuildParameter(number.Groups["name"].Value, null, number.Groups["scalar"].Value));
            else if (k > 0 && block.Success)
                read.Add(new BuildParameter(block.Groups["name"].Value, null, Block: block.Groups["type"].Value,
                    Holds: block.Groups["holds"] is { Success: true } holds && !generics.Contains(holds.Value) ? holds.Value : null));
            else
                throw new BuildProblem(parameters.Index,
                    $"a library pass takes uint i (its thread), then numbers (uint, int, float), List<T>s and blocks its calls pass it: {name}(uint i, Pool<T> pool, Field wind, float strength).");
        }

        if (read.Count(parameter => parameter.IsNumber) > StackBuild.MaxArguments)
            throw new BuildProblem(parameters.Index, $"a pass takes at most {StackBuild.MaxArguments} numbers after i.");
        return [.. read];
    }
}
