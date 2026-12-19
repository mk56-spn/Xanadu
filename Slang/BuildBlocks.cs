using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// One list a block keeps: <c>[Size(w * h)] List&lt;float&gt; cells;</c>, <c>[History(cells)] List&lt;float&gt; before;</c>,
/// <c>Stored&lt;T&gt; name;</c> in the block's struct.
/// </summary>
/// <param name="Kind">List, Stored, or Block: a block of its own, sized from this one's (<c>Slots(n) places;</c>).</param>
/// <param name="Type">What a list holds, or the inner block's name.</param>
/// <param name="Size">A list's size, over the block's sizes and the module's constants; null for one of one or a history.</param>
/// <param name="History">For a history, the part it is last frame's of; null otherwise.</param>
/// <param name="Copies">Marked <c>[Copies]</c>: its count (a List or Stored's first uint, an inner block's own
/// <c>[Copies]</c> part) is what a draw's <c>copies: name</c> draws by.</param>
public sealed record BlockPart(string Name, string Kind, string Type, BuildExpression? Size, string? History, bool Copies = false,
    bool Reported = false)
{
    /// <summary>An inner block's sizes, over this block's sizes and the module's constants; none for a list.</summary>
    public BuildExpression[] Sizes { get; init; } = [];

    /// <summary>What a generic inner block holds (<c>uint</c> in <c>Gathered&lt;uint&gt;(n) alive;</c>); null otherwise.</summary>
    public string? Holds { get; init; }
}

/// <summary>
/// A block a library module declares: a struct that owns its lists, its passes and its functions, used by declaring it in
/// a stack (<c>[Size(640, 360)] Field field;</c>).
/// <code>
/// [Block(w, h)]
/// public struct Field
/// {
///     public uint w, h;                        // its sizes, as the declaration gives them
///     [Size(w * h)] List&lt;float&gt; cells;        // its lists
///     [History(cells)] List&lt;float&gt; before;
///     public float at(float2 uv) { … }          // its functions, called on it: field.at(uv)
/// };
/// [Pass(64, over: w * h)]                     // its passes take it first, called on it in graph(): field.spread(fade, spread)
/// public void spread(uint i, Field f, float fade, float amount) { … }
/// </code>
/// </summary>
/// <param name="Sizes">Its size names, in order: the <c>uint</c> fields the declaration's <c>[Size(…)]</c> fills.</param>
/// <param name="Fields">Every field in order, sizes and parts: what its made-up constructor takes.</param>
/// <param name="Generic">The type it holds, as its struct names it (<c>T</c> in <c>Events&lt;T&gt;</c>); null for a block of fixed types.</param>
public sealed record BlockType(string Name, StackLibrary Library, string[] Sizes, BlockPart[] Parts, string[] Fields, string? Generic = null,
    BlockImagePart[]? Images = null, bool UsesWorld = false)
{
    /// <summary>Images owned by this block (empty when none).</summary>
    public BlockImagePart[] Images { get; } = Images ?? [];

    /// <summary>It may be declared <c>[Cached]</c>: none of its parts, all the way down, is a history that turns every frame.</summary>
    public bool Cacheable => System.Array.TrueForAll(Parts, part =>
        part.History is null && (part.Kind != "Block" || StackLibrary.Block(part.Type) is not { Cacheable: false }));
}

/// <summary>Reads blocks out of a library module, prepares them for Slang, and lays one out where a stack declares it.</summary>
internal static partial class BuildBlocks
{
    [GeneratedRegex(@"(?<uw1>\[\s*UsesWorld\s*\]\s*)?\[\s*Block\s*(?:\((?<sizes>[^\]]*)\))?\s*\]\s*(?<uw2>\[\s*UsesWorld\s*\]\s*)?(?<head>(?:public\s+)?struct\s+)(?<name>\w+)\s*(?:<\s*(?<generic>\w+)\s*(?::\s*[\w.]+\s*)?>)?\s*\{")]
    public static partial Regex BlockDeclaration();

    [GeneratedRegex(@"^(?<attributes>(?:\[\s*\w+\s*(?:\([^\]]*\))?\s*\]\s*)*)(?:public\s+)?(?<kind>List|Stored|uint|[A-Z]\w*)\b\s*(?:<\s*(?<type>[\w:.]+)\s*>)?\s*(?<call>\((?<sizes>[^()]*)\))?\s*(?<names>\w+(?:\s*,\s*\w+)*)\s*$", RegexOptions.Singleline)]
    private static partial Regex Field();

    [GeneratedRegex(@"\[\s*(?<word>Size|History|Copies|Reported)\s*(?:\((?<argument>[^\]]*)\))?\s*\]")]
    private static partial Regex PartAttribute();

    /// <summary>A field statement of a block's body: its text and where it sits.</summary>
    private readonly record struct Statement(string Text, int Start, int End);

    /// <summary>The statements at the top of a struct's body that aren't functions: its fields.</summary>
    private static List<Statement> Fields(string code, int open, int close)
    {
        var fields = new List<Statement>();
        int start = open + 1;
        for (int i = open + 1; i < close; i++)
        {
            if (code[i] == '{')
            {
                // A function's body (or an initialiser's): what came before it is no field.
                i = BuildText.Matching(code, i);
                start = i + 1;
            }
            else if (code[i] == ';')
            {
                if (code[start..i].Trim() is { Length: > 0 } text)
                    fields.Add(new Statement(text, start + (code[start..i].Length - code[start..i].TrimStart().Length), i + 1));
                start = i + 1;
            }
        }

        return fields;
    }

    /// <summary>Every block <paramref name="code"/> (comments blanked) declares; throws <see cref="BuildProblem"/> for one written wrong.</summary>
    public static List<BlockType> Read(string code, StackLibrary library)
    {
        var blocks = new List<BlockType>();
        foreach (Match match in BlockDeclaration().Matches(code))
        {
            string name = match.Groups["name"].Value;
            string[] sizes = match.Groups["sizes"].Success
                ? [.. match.Groups["sizes"].Value.Split(',', System.StringSplitOptions.TrimEntries | System.StringSplitOptions.RemoveEmptyEntries)]
                : [];
            int open = match.Index + match.Length - 1, close = BuildText.Matching(code, open);
            if (close < 0)
                throw new BuildProblem(match.Index, $"the block {name} needs a body in braces.");
            var parts = new List<BlockPart>();
            var imageParts = new List<BlockImagePart>();
            var fields = new List<string>();
            foreach (Statement statement in Fields(code, open, close))
            {
                if (BlockImages.TryRead(statement.Text, statement.Start, library.Constant, out BlockImagePart? imagePart))
                {
                    imageParts.Add(imagePart!);
                    continue;
                }

                Match field = Field().Match(statement.Text);
                if (!field.Success)
                    throw new BuildProblem(statement.Start,
                        $"a block holds its sizes (uint {string.Join(", ", sizes)}) and its lists ([Size(n)] List<T>, [History(list)] List<T>, Stored<T>), then its functions.");
                string kind = field.Groups["kind"].Value;
                string[] names = [.. field.Groups["names"].Value.Split(',', System.StringSplitOptions.TrimEntries)];
                Dictionary<string, string> attributes = PartAttribute().Matches(field.Groups["attributes"].Value)
                    .ToDictionary(attribute => attribute.Groups["word"].Value, attribute => attribute.Groups["argument"].Value.Trim());
                if (kind == "uint")
                {
                    if (names.Any(size => !sizes.Contains(size)) || attributes.Count > 0 || field.Groups["call"].Success)
                        throw new BuildProblem(statement.Start, $"a block's uints are its sizes, as [Block({string.Join(", ", sizes)})] names them.");
                    fields.AddRange(names);
                    continue;
                }

                bool inner = kind is not ("List" or "Stored");
                if (!inner && field.Groups["call"].Success)
                    throw new BuildProblem(statement.Start, $"a block's {kind} is sized by [Size(n)] before it, or is one of one: [Size(n)] List<T> {names[0]};.");
                bool copies = attributes.Remove("Copies");
                bool reported = attributes.Remove("Reported");
                if (copies && names.Length > 1)
                    throw new BuildProblem(statement.Start, "[Copies] marks one part: declare it on its own.");
                foreach (string part in names)
                {
                    string type = field.Groups["type"].Value;
                    if (copies && parts.Exists(other => other.Copies))
                        throw new BuildProblem(statement.Start, $"the block {name} draws by one count: only one part is [Copies].");
                    if (inner)
                    {
                        if (attributes.Count > 0 || reported)
                            throw new BuildProblem(statement.Start, $"a block in a block takes no attributes but [Copies]: its sizes go in brackets, {kind}(n) {part};.");
                        parts.Add(new BlockPart(part, "Block", kind, null, null, copies)
                        {
                            Sizes = [.. BuildText.SplitTop(field.Groups["sizes"].Value).Where(size => size.Trim().Length > 0)
                                .Select(size => BuildPasses.ParseAt(size, statement.Start))],
                            Holds = type.Length > 0 ? type : null,
                        });
                        fields.Add(part);
                        continue;
                    }

                    BuildExpression? size = attributes.TryGetValue("Size", out string? text) ? BuildPasses.ParseAt(text, statement.Start) : null;
                    string? history = attributes.GetValueOrDefault("History");
                    if (kind == "List" && (size is null) == (history is null))
                        throw new BuildProblem(statement.Start, $"a block's list says its size or what it is the history of: [Size(n)] or [History(list)] List<T> {part};.");
                    if (copies && !(type == "uint" && history is null))
                        throw new BuildProblem(statement.Start, $"[Copies] goes on a block's Stored<uint>, [Size(n)] List<uint> or inner block: what it counts is what copies: draws by.");
                    if (kind != "List" && attributes.Count > 0)
                        throw new BuildProblem(statement.Start, $"a {kind} in a block takes no attributes but [Copies] and [Reported].");
                    if (history is not null && parts.Find(of => of.Name == history) is not { Kind: "List" })
                        throw new BuildProblem(statement.Start, $"{part} is the history of {history}, which isn't a List the block holds before it.");
                    parts.Add(new BlockPart(part, kind, type, size, history, copies, reported));
                    fields.Add(part);
                }
            }

            if (sizes.FirstOrDefault(size => !fields.Contains(size)) is { } missing)
                throw new BuildProblem(match.Index, $"the block {name} is sized by {missing}, so it holds uint {missing};.");
            bool usesWorld = match.Groups["uw1"].Success || match.Groups["uw2"].Success;
            blocks.Add(new BlockType(name, library, sizes, [.. parts], [.. fields],
                match.Groups["generic"] is { Success: true } generic ? generic.Value : null, [.. imageParts], usesWorld));
        }

        return blocks;
    }

    /// <summary>
    /// The module's blocks as Slang builds them: <c>[Block]</c> and the parts' attributes blanked, a constructor taking every
    /// field in order added on the closing brace's line, and a Stored part named in the body read as its one element.
    /// </summary>
    public static string Prepared(string source, string code)
    {
        var spans = new List<(int, int, string)>();
        foreach (Match match in BlockDeclaration().Matches(code))
        {
            int open = match.Index + match.Length - 1, close = BuildText.Matching(code, open);
            if (close < 0)
                continue;
            int attributeEnd = match.Groups["head"].Index;
            spans.Add((match.Index, attributeEnd, ""));
            var parameters = new List<string>();
            var stored = new List<string>();
            List<Statement> statements = Fields(code, open, close);
            foreach (Statement statement in statements)
            {
                if (BlockImages.IsImage(statement.Text))
                {
                    spans.Add((statement.Start, statement.End, ""));
                    continue;
                }

                Match field = Field().Match(statement.Text);
                if (!field.Success)
                    continue;
                foreach (Match attribute in PartAttribute().Matches(field.Groups["attributes"].Value))
                    spans.Add((statement.Start + attribute.Index, statement.Start + attribute.Index + attribute.Length, ""));
                if (field.Groups["call"] is { Success: true } call)
                    spans.Add((statement.Start + call.Index, statement.Start + call.Index + call.Length, ""));
                string kind = field.Groups["kind"].Value, holds = field.Groups["type"].Value;
                string type = kind switch
                {
                    "uint" => "uint",
                    "List" or "Stored" => $"List<{holds}>",
                    _ => holds.Length > 0 ? $"{kind}<{holds}>" : kind,
                };
                foreach (string name in field.Groups["names"].Value.Split(',', System.StringSplitOptions.TrimEntries))
                {
                    parameters.Add($"{type} {name}");
                    if (kind == "Stored")
                        stored.Add(name);
                }
            }

            foreach (string name in stored)
                foreach (Match use in Regex.Matches(code[..close], $@"(?<![\w.:<]){name}\b"))
                    if (use.Index > open && !statements.Exists(statement => use.Index >= statement.Start && use.Index < statement.End))
                        spans.Add((use.Index, use.Index + use.Length, $"{name}[0]"));
            string assigned = string.Concat(parameters.Select(parameter => parameter[(parameter.LastIndexOf(' ') + 1)..])
                .Select(name => $" this.{name} = {name};"));
            spans.Add((close, close, $"public __init({string.Join(", ", parameters)}) {{{assigned} }} "));
        }

        return spans.Count == 0 ? source : BuildText.Replaced(source, spans);
    }

    /// <summary>
    /// Block <paramref name="block"/> declared as <paramref name="name"/> with <paramref name="sizes"/> (holding
    /// <paramref name="holds"/>, for a generic one): its parts added to <paramref name="buffers"/> by their path
    /// (<c>name_part</c>, <c>name_inner_part</c> for a block it holds), its history parts last frame's of theirs, and the
    /// bundle that hands them to its struct, built inside out.
    /// </summary>
    /// <param name="cached">Declared <c>[Cached]</c>: its lists are filled once and kept until the values they're built from move.</param>
    /// <param name="declared">The stack's declaration the lists belong to: <paramref name="name"/> for the outermost block.</param>
    /// <param name="shared">Declared <c>[Shared]</c>: every list is the frame's, the same for every graph declaring it.</param>
    public static BuildBundle Lay(BlockType block, string name, string? holds, long[] sizes, bool cached, int start, int end,
        List<BuildBuffer> buffers, string? declared = null, bool shared = false, List<BuildImage>? images = null)
    {
        declared ??= name;
        string? counted = null;
        var built = new Dictionary<string, string>();
        var laidImages = new Dictionary<string, int>();
        string? Held(string? type) => type is not null && type == block.Generic ? holds : type;
        var given = new Dictionary<string, BuildValue>();
        for (int k = 0; k < sizes.Length; k++)
            given[block.Sizes[k]] = BuildValue.Of(sizes[k]);
        BuildValue? Lookup(string word) => given.TryGetValue(word, out BuildValue value) ? value : block.Library.Constant(word);
        long Count(BuildExpression size, string what)
        {
            BuildValue value = BuildPasses.Evaluate(size, start, Lookup);
            if (!value.Whole || value.Long < 1)
                throw new BuildProblem(start, $"{name}'s {what} comes to {value}; it is a whole number, at least 1.");
            return value.Long;
        }

        foreach (BlockPart part in block.Parts)
        {
            string own = $"{name}_{part.Name}";
            if (part.History is { } of)
            {
                int source = buffers.FindIndex(buffer => buffer.Name == $"{name}_{of}");
                buffers.Add(new BuildBuffer(own, Held(part.Type)!, buffers[source].Count, false, start, end, Bundle: declared, Source: source));
                continue;
            }

            if (part.Kind == "Block")
            {
                if (StackLibrary.Block(part.Type) is not { } inner)
                    throw new BuildProblem(start, $"{block.Name}'s {part.Name} is a {part.Type}, which no library module ships as a block.");
                string? within = Held(part.Holds);
                if ((within is null) != (inner.Generic is null) || part.Sizes.Length != inner.Sizes.Length)
                    throw new BuildProblem(start, $"{block.Name}'s {part.Name} is declared as {inner.Name}{(inner.Generic is null ? "" : "<T>")}({string.Join(", ", inner.Sizes)}) {part.Name};.");
                long[] innerSizes = [.. part.Sizes.Select((size, k) => Count(size, $"{part.Name}'s {inner.Sizes[k]}"))];
                BuildBundle laid = Lay(inner, own, within, innerSizes, cached, start, end, buffers, declared, shared, images);
                built[part.Name] = $"{laid.Type}({laid.Made})";
                if (part.Copies)
                    counted = laid.CountIn
                        ?? throw new BuildProblem(start, $"{block.Name}'s {part.Name} is [Copies], but a {inner.Name} has no count to draw by.");
                continue;
            }

            long count = part.Size is { } size ? Count(size, part.Name) : 1;
            if (part.Copies)
                counted = own;
            buffers.Add(new BuildBuffer(own, Held(part.Type)!, count, false, start, end, Cached: cached, Bundle: declared, Shared: shared,
                Stored: part.Kind == "Stored", Reported: part.Reported));
        }

        if (images is not null && block.Images.Length > 0)
            BlockImages.Lay(block, name, declared, start, end, images, laidImages);

        string made = string.Join(", ", block.Fields.Select(field =>
            System.Array.IndexOf(block.Sizes, field) is var k and >= 0 ? $"{sizes[k]}u"
            : built.TryGetValue(field, out string? inner) ? inner : $"{name}_{field}"));
        return new BuildBundle(name, holds is null ? block.Name : $"{block.Name}<{holds}>", start, end, made, counted)
        {
            Block = block, Sizes = given, Images = laidImages,
        };
    }
}
