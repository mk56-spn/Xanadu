using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// XSlang's back end to the runner (Docs/xslang/migration.md §8, batch B): a program's sections as plain Slang, and the
/// plan's parts (<see cref="BuildParts"/>) from the typed program, never from text. Offsets are the lowered body's,
/// so the build's <see cref="StackBuild.Rewrite"/> places bindings where the declarations were.
/// </summary>
internal sealed class XsBuild(XsProgram program)
{
    private readonly StringBuilder _out = new();
    private readonly List<BuildImage> _images = [];
    private readonly List<(Declaration Declared, int Start, int End)> _buffers = [];
    private readonly List<BuildPass> _passes = [];
    private readonly List<(SystemItem System, int Pass)> _systems = [];
    private readonly List<(UseItem Use, int At)> _uses = [];

    /// <summary>The lowered body so far.</summary>
    public StringBuilder Out => _out;

    /// <summary>Whether the program declares or runs anything: a graph, not a lone shade.</summary>
    public bool Graphs => program.Items.Any(item => item is not SlangItem);

    /// <summary>Appends one file as plain Slang, recording what it declares and runs at their places in the body.</summary>
    public void Append(XsFile file)
    {
        int at = 0;
        foreach (Item item in file.Items)
        {
            _out.Append(file.Text, at, item.At.Start - at);
            at = item.At.End;
            int start = _out.Length;
            string written = item.At.Of(file.Text);
            switch (item)
            {
                case SlangItem:
                    XSlang.Token first = file.Tokens.First(token => token.Start == item.At.Start);
                    _out.Append(first.Is("const") ? "static " + written : written);
                    break;
                case ImageItem image:
                    _out.Append(written);
                    _images.Add(Image(image, start, _out.Length));
                    break;
                case ListItem or ResourceItem:
                    _out.Append(written);
                    _buffers.Add(((Declaration)item, start, _out.Length));
                    break;
                case SystemItem { Domain: OnceDomain or IndexDomain } system:
                    _systems.Add((system, _passes.Count));
                    _passes.Add(Compute(system, start));
                    _out.Append(Threads(file, system));
                    break;
                case SystemItem { Domain: PixelDomain pixels } system:
                    _systems.Add((system, _passes.Count));
                    _passes.Add(new BuildPass(system.Name, BuildPasses.PixelTile.Width * BuildPasses.PixelTile.Height, null, null, [], start, start)
                    {
                        Pixels = BuildPasses.PixelTile,
                        Signature = "ItemInput i, Canvas canvas",
                    });
                    _out.Append(Pixels(file, system, pixels));
                    break;
                case UseItem { Name: "present" } use:
                    _uses.Add((use, start));
                    _out.Append(Emit.Blank(written));
                    break;
                default:
                    throw new XsError(file.Label, item.Line, $"the back end doesn't build {Unbuilt(item)} yet (Docs/xslang/migration.md §0, batches C–E)");
            }
        }

        _out.Append(file.Text, at, file.Text.Length - at);
    }

    /// <summary>After the last file: the presents' draws, and the plan's parts with the steps ordered from what each reads and writes.</summary>
    public BuildParts Finish()
    {
        List<BuildStep> steps = [];
        foreach (SystemItem system in Ordered())
        {
            int pass = _systems.First(entry => entry.System == system).Pass;
            steps.Add(new BuildCall(_passes[pass].Start, pass, []));
        }

        foreach ((UseItem use, int at) in _uses)
        {
            string shown = use.Arguments is [string one] ? one : "";
            int colour = _images.FindIndex(image => image.Name == shown);
            if (colour < 0)
                throw new XsError(Label(use), use.Line, "present shows one of the stack's images: present(shown);");
            if (!_images[colour].Size.Box)
                throw new XsError(Label(use), use.Line, $"{shown} isn't the item's size; present of other sizes isn't built yet");
            string name = $"present_{shown}";
            _out.Append($"\n#line 1 \"{PresentDraws.Label}\"\n");
            int start = _out.Length;
            _out.Append($"ItemVertex {name}(ItemVertex v) {{ return v; }}\n")
                .Append($"float4 {name}_look(ItemInput i, Canvas canvas) {{ return {shown}[group.pixel]; }}\n");
            steps.Add(new BuildDraw(at, _passes.Count, [BuildDraw.Frame]));
            _passes.Add(new BuildPass(name, 1, null, null, [], start, start)
            {
                Draw = (1, 1, name + "_look", [new DrawOutput(null, "float4")]),
                CoversBox = true,
            });
        }

        var constants = new BuildConstants(_out.ToString());
        List<BuildBuffer> buffers = [.. _buffers.Select(entry => Buffer(entry.Declared, entry.Start, entry.End, constants))];
        return new BuildParts(buffers, _images, _passes, steps);
    }

    /// <summary>
    /// The systems, each after every system writing what it reads (its domain's image is a write, <c>reads</c> are reads;
    /// <c>writes</c> are writes), the rest in the order written. A loop is an error.
    /// </summary>
    private List<SystemItem> Ordered()
    {
        SystemItem[] systems = [.. _systems.Select(entry => entry.System)];
        IEnumerable<string> Writes(SystemItem system) => system.Own is { } own ? system.Writes.Append(own) : system.Writes;
        List<SystemItem> ordered = [];
        HashSet<SystemItem> placed = [];
        while (ordered.Count < systems.Length)
        {
            SystemItem? next = systems.FirstOrDefault(system => !placed.Contains(system)
                && !systems.Any(writer => writer != system && !placed.Contains(writer)
                    && Writes(writer).Intersect(system.Reads.Concat(system.Writes)).Any()));
            if (next is null)
            {
                SystemItem stuck = systems.First(system => !placed.Contains(system));
                throw new XsError(Label(stuck), stuck.Line, $"{stuck.Name} waits on a system that waits on it: what they read and write makes a loop");
            }

            ordered.Add(next);
            placed.Add(next);
        }

        return ordered;
    }

    /// <summary>
    /// A system run over numbers: <c>once</c> is one thread; <c>each i &lt; n</c> a thread each, n read on the CPU when
    /// it can be. With <c>max</c>, the bound starts that many and the count (read on the GPU) turns the rest away.
    /// </summary>
    private static BuildPass Compute(SystemItem system, int start)
    {
        (int threads, string over) = system.Domain is IndexDomain index ? (BuildPasses.PassThreads, index.Most ?? index.Count) : (1, "1");
        return new BuildPass(system.Name, threads, BuildPasses.ParseAt(over, start), null, [], start, start)
        {
            OverName = System.Text.RegularExpressions.Regex.IsMatch(over, @"^\w+$") ? over : null,
        };
    }

    /// <summary>A system over numbers as the function a compute pass calls, every line where it was.</summary>
    private static string Threads(XsFile file, SystemItem system)
    {
        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        string index = system.Domain is IndexDomain counted ? counted.Index : "xanaduOnce";
        var text = new StringBuilder($"void {system.Name}(uint {index})").Append(Emit.Blank(header)).Append('{');
        if (system.Domain is IndexDomain { Most: not null } bounded)
            text.Append($" if ({index} >= ({bounded.Count})) return;");
        return text.Append(system.Body.Of(file.Text)).Append('}').ToString();
    }

    /// <summary>A list (its rows) or a resource (one row, read by its plain name) as the plan's buffer.</summary>
    private BuildBuffer Buffer(Declaration declared, int start, int end, BuildConstants constants)
    {
        if (declared is ResourceItem)
            return new BuildBuffer(declared.Name, declared.Type, 1, false, start, end, Stored: true);
        var list = (ListItem)declared;
        BuildValue size = BuildPasses.Evaluate(BuildPasses.ParseAt(list.Size, start), start, constants.Of);
        if (!size.Whole || size.Long < 1)
            throw new XsError(Label(list), list.Line, $"a list's size is a whole number of rows, at least 1 ({list.Name} has {size})");
        return new BuildBuffer(list.Name, list.Type, size.Long, false, start, end);
    }

    /// <summary>A pixel system as the function a pixel pass calls, every line where it was.</summary>
    private static string Pixels(XsFile file, SystemItem system, PixelDomain pixels)
    {
        // The header up to the body's brace becomes the signature, padded to its height.
        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        var text = new StringBuilder($"void {system.Name}(ItemInput i, Canvas canvas)").Append(Emit.Blank(header));
        text.Append($"{{ Pixel {pixels.Pixel} = Pixel(group.pixel, canvas);");
        List<(Span, string)> values = [];
        for (int k = 0; k + 2 < file.Tokens.Count; k++)
        {
            XSlang.Token row = file.Tokens[k];
            if (row.Start >= system.Body.Start && row.End <= system.Body.End && row.Text == pixels.Pixel
                && file.Tokens[k + 1].Is(".") && file.Tokens[k + 2].Text == "value" && !(k > 0 && file.Tokens[k - 1].Is(".")))
                values.Add((new Span(row.Start - system.Body.Start, file.Tokens[k + 2].End - system.Body.Start), $"{pixels.Image}[{pixels.Pixel}.at]"));
        }

        return text.Append(Emit.Replaced(system.Body.Of(file.Text), values)).Append('}').ToString();
    }

    private static BuildImage Image(ImageItem image, int start, int end) => new(image.Name,
        Texel.Of(image.Type, null)?.Format ?? throw new XsError("", image.Line, $"an image holds {string.Join(", ", Texel.Types)}; not {image.Type}"),
        image.Type, 0, start, end, image.Life switch
        {
            XSlang.ImageLife.Cached => ImageLife.Cached,
            XSlang.ImageLife.Kept => ImageLife.Kept,
            _ => ImageLife.Frame,
        });

    /// <summary>The images with each <c>previous</c> made its source's history.</summary>
    public void Link()
    {
        foreach (ImageItem image in program.Items.OfType<ImageItem>().Where(image => image.Previous is not null))
        {
            int k = _images.FindIndex(declared => declared.Name == image.Name);
            int source = _images.FindIndex(declared => declared.Name == image.Previous);
            BuildImage of = _images[source];
            if (of.Life != ImageLife.Frame)
                throw new XsError(Label(image), image.Line, $"{of.Name} is {of.Life.ToString().ToLowerInvariant()}: it holds last frame's texels already, so it needs no previous");
            if (image.Type != of.Type)
                throw new XsError(Label(image), image.Line, $"{of.Name} holds {of.Type}, so {image.Name} does too");
            _images[k] = _images[k] with { Life = ImageLife.History, Source = source, Format = of.Format };
        }
    }

    private string Label(Item item) => program.Files.First(file => file.Items.Contains(item)).Label;

    private static string Unbuilt(Item item) => item switch
    {
        QueryItem => "queries",
        ComponentItem => "components",
        TagItem => "tags",
        UseItem use => $"the use {use.Name}",
        SystemItem => "systems over entities or rows",
        _ => "this",
    };
}

/// <summary>The plan's parts as a front end hands them to <see cref="StackBuild.From"/>, in place of reading the body's text.</summary>
public sealed record BuildParts(List<BuildBuffer> Buffers, List<BuildImage> Images, List<BuildPass> Passes, List<BuildStep> Steps);
