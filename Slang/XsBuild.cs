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
/// <param name="access">What each pass's compiled code reads and writes, from a compile before: null on the first.</param>
internal sealed class XsBuild(XsProgram program, string owner, XsAccess? access = null)
{
    private readonly XsWorld _world = new(program, owner);
    private readonly StringBuilder _out = new();
    private readonly List<BuildImage> _images = [];
    private readonly List<(Declaration Declared, int Start, int End)> _buffers = [];
    private readonly List<BuildPass> _passes = [];
    private readonly List<(SystemItem System, int Pass)> _systems = [];
    private readonly List<(UseItem Use, int At)> _uses = [];
    private readonly List<(BlockItem Block, string Label, int Start, int End)> _blocks = [];
    private readonly List<(UseItem Use, int At)> _blockUses = [];
    private int _textures;
    private readonly Dictionary<SystemItem, (UseItem Use, int At)> _blockRuns = [];

    /// <summary>The images each draw merges into; none for one into the frame.</summary>
    private readonly Dictionary<SystemItem, string[]> _targets = [];

    /// <summary>The lowered body so far.</summary>
    public StringBuilder Out => _out;

    /// <summary>The systems' names in the order they run; set by <see cref="Finish"/>.</summary>
    public string[] Order { get; private set; } = [];

    /// <summary>The world groups its systems run in, in order; set by <see cref="Finish"/>.</summary>
    public GraphGroup[] Groups { get; private set; } = [];

    /// <summary>Whether the program declares or runs anything: a graph, not a lone shade.</summary>
    public bool Graphs => program.Items.Any(item => item is not (SlangItem or UniformItem or TextureItem));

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
                    _out.Append(Bare(file, item));
                    _images.Add(Image(image, start, _out.Length, new BuildConstants(_out.ToString())));
                    break;
                case ListItem or ResourceItem or InboxItem or OutboxItem:
                    _out.Append(Bare(file, item));
                    _buffers.Add(((Declaration)item, start, _out.Length));
                    break;
                case BlockItem block:
                    _out.Append(XsBlocks.Room(file, block));
                    _blocks.Add((block, file.Label, start, _out.Length));
                    break;
                case SystemItem { Domain: MeshletDomain meshlet } system:
                    _systems.Add((system, _passes.Count));
                    (string meshed, BuildPass mesh) = XsMeshDraws.Lower(file, system, meshlet, [.. program.Items.OfType<ImageItem>()], new BuildConstants(_out.ToString()), start,
                        out string[] meshTargets);
                    _targets[system] = meshTargets;
                    _passes.Add(mesh);
                    _out.Append(meshed);
                    break;
                case SystemItem { Draws: true } system:
                    _systems.Add((system, _passes.Count));
                    (string drawn, BuildPass draw) = XsDraws.Lower(file, system, [.. program.Items.OfType<ListItem>()], [.. program.Items.OfType<ImageItem>()], start, out string[] targets);
                    _targets[system] = targets;
                    _passes.Add(draw);
                    _out.Append(drawn);
                    break;
                case SystemItem { Domain: EntityDomain entities } system:
                    _systems.Add((system, _passes.Count));
                    _out.Append(_world.Entities(file, system, entities, start, out BuildPass over));
                    _passes.Add(over);
                    break;
                case UniformItem:
                    _out.Append(written);
                    break;
                case TextureItem texture:
                    // The host's textures sit in set 2 from 3 up, after the item's, the screen's and the depth's, in the order declared.
                    _out.Append($"[[vk::binding({3 + _textures++}, 2)]] {(texture.Layers ? "Sampler2DArray" : "Sampler2D")} {texture.Name};").Append(Emit.Blank(written));
                    break;
                case ComponentItem component:
                    _out.Append(XsWorld.Component(file, component));
                    break;
                case TagItem tag:
                    _out.Append(XsWorld.Tag(tag) + Emit.Blank(written));
                    break;
                case QueryItem query:
                    _out.Append(_world.Query(file, query, start));
                    break;
                case SystemItem { Domain: RowDomain rows } system:
                    _systems.Add((system, _passes.Count));
                    _passes.Add(RowPass(system, rows, start));
                    _out.Append(Rows(file, system, rows, _world.Body(file, system)));
                    break;
                case SystemItem { Domain: OnceDomain or IndexDomain } system:
                    _systems.Add((system, _passes.Count));
                    _passes.Add(XsCompute.Pass(system, start, () => new BuildConstants(_out.ToString()), Label(system)));
                    _out.Append(XsCompute.Function(file, system, _world.Body(file, system)));
                    break;
                case SystemItem { Domain: PixelDomain pixels } system:
                    _systems.Add((system, _passes.Count));
                    // Over an image of its own size, the pass covers that image, not the box.
                    bool sized = program.Items.OfType<ImageItem>().Any(image => image.Name == pixels.Image && (image.Scale ?? image.Width) is not null);
                    _passes.Add(new BuildPass(system.Name, BuildPasses.PixelTile.Width * BuildPasses.PixelTile.Height, null, null, [], start, start)
                    {
                        Pixels = BuildPasses.PixelTile,
                        PixelsOver = sized ? pixels.Image : null,
                        Signature = "ItemInput xanaduInput, Canvas xanaduCanvas",
                    });
                    bool screen = program.Items.OfType<ImageItem>().Any(image => image.Name == pixels.Image && (image.Life == XSlang.ImageLife.Shared || image.View) && image.Width is null);
                    _out.Append(Pixels(file, system, pixels, screen, _world.Swaps(file, system)));
                    break;
                case UseItem { OnBlock: not null } use:
                    _out.Append(Emit.Blank(written));
                    _blockUses.Add((use, start));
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
        if (_world.Any)
            _world.Tail(_out, _passes);
        // A block's run takes the systems it is lent (motif.rebuild(make)) out of the frame's own order.
        var lent = new Dictionary<string, int>();
        (SystemItem System, int Pass)[] own = [.. _systems];
        foreach ((UseItem use, int at) in _blockUses)
        {
            List<(SystemItem System, int Pass)> given = [.. own.Where(entry => use.Arguments.Any(argument => argument.Trim() == entry.System.Name))];
            foreach ((SystemItem system, int pass) in given)
                lent[system.Name] = lent.TryAdd(system.Name, pass) ? pass
                    : throw new XsError(Label(use), use.Line, $"{system.Name} is lent to two block runs; a system runs in one place");
            _systems.RemoveAll(given.Contains);
            SystemItem run = XsSteps.BlockRun(use, [.. given.Select(entry => entry.System)]);
            _systems.Add((run, -1));
            _blockRuns[run] = (use, at);
        }

        BuildStep Step(SystemItem system)
        {
            if (_blockRuns.TryGetValue(system, out (UseItem Use, int At) run))
                return XsSteps.BlockStep(run.Use, run.At, name => lent.TryGetValue(name, out int pass) ? pass : null);
            int pass = _systems.First(entry => entry.System == system).Pass, at = _passes[pass].Start;
            string[] targets = _targets.GetValueOrDefault(system) ?? [];
            if (!system.Draws)
                return XsCompute.Call(system, pass, at);
            int[] images = [.. targets.Select(target => _images.FindIndex(image => image.Name == target))];
            if (images.FirstOrDefault(image => _images[image].Size != _images[images[0]].Size, -1) is var other and >= 0)
                throw new XsError(Label(system), system.Line, $"{system.Name} draws into {targets[0]} and {_images[other].Name}, which have different sizes; all targets of one draw must share one size");
            int depth = XsDepth.Of(system, _passes[pass], images, _images, Label(system));
            return XsCompute.When(new BuildDraw(at, pass, images.Length == 0 ? [BuildDraw.Frame] : images, depth), system.When, at);
        }

        HashSet<string> declared = [.. program.Items.OfType<Declaration>().Select(item => item.Name)];
        // What a system's code reads and writes, and the images it draws into; a block's run, its lent systems'.
        (IEnumerable<string>, IEnumerable<string>) Found(SystemItem system)
        {
            int[] passes = _blockRuns.TryGetValue(system, out (UseItem Use, int At) run)
                ? [.. run.Use.Arguments.Select(argument => argument.Trim()).Where(lent.ContainsKey).Select(name => lent[name])]
                : [_systems.First(entry => entry.System == system).Pass];
            (string[] Reads, string[] Writes)[] found = access is null ? [] : [.. passes.Select(access.Of)];
            return (found.SelectMany(each => each.Reads).Concat(XsAccess.Launching(system, declared)),
                found.SelectMany(each => each.Writes).Concat(_targets.GetValueOrDefault(system) ?? []));
        }

        List<SystemItem> ordered = XsOrder.Of(_systems.Select(entry => entry.System), Label, Found);
        Order = [.. ordered.Select(system => system.Name)];
        GraphGroup[] groups = [];
        List<BuildStep> steps = _world.Any ? _world.Groups(ordered, Step, _passes, out groups) : [];
        Groups = groups;
        // A draw merged into the frame lands on what present shows: after the presents.
        bool OnFrame(SystemItem system) => system.Draws && (_targets.GetValueOrDefault(system) ?? []).Length == 0;
        var picked = new Dictionary<BuildPicked, string>();
        SystemItem[] written = [.. _systems.Select(entry => entry.System)];
        steps.AddRange(XsSteps.Of([.. ordered.Where(system => system.Group is null && !OnFrame(system))], written, Step,
            system => _systems.First(entry => entry.System == system).Pass, picked));

        foreach ((UseItem use, int at) in _uses)
            steps.Add(XsPresent.Lower(use, at, Label(use), _images, _passes, _out));

        steps.AddRange(ordered.Where(system => system.Group is null && OnFrame(system)).Select(Step));
        var constants = new BuildConstants(_out.ToString());
        List<BuildBuffer> buffers = [.. _buffers.Select(entry => Buffer(entry.Declared, entry.Start, entry.End, constants))];
        XsHistory.Lists(buffers, [.. _buffers.Select(entry => entry.Declared)], Label);
        List<BuildBundle> bundles = _world.Any ? _world.Bundles(buffers, constants) : [];
        bundles.AddRange(_blocks.Select(entry => XsBlocks.Lay(entry.Block, entry.Label, entry.Start, entry.End, constants, buffers)));
        return new BuildParts(buffers, _images, _passes, XsSteps.Bind(steps, picked, buffers), bundles);
    }

    /// <summary>A system over a list's rows: a thread a row, as many as the list holds.</summary>
    private BuildPass RowPass(SystemItem system, RowDomain rows, int start)
    {
        ListItem list = program.Items.OfType<ListItem>().FirstOrDefault(declared => declared.Name == rows.List)
            ?? throw new XsError(Label(system), system.Line, $"{system.Name} runs over the rows of {rows.List}, which isn't a list");
        if (rows.Columns.FirstOrDefault(column => column.Type != list.Type) is { } wrong)
            throw new XsError(Label(system), system.Line, $"{rows.List}'s rows are {list.Type}, not {wrong.Type}");
        if (list.Size is null)
            throw new XsError(Label(system), system.Line, $"{rows.List} is sized by the host, so {system.Name} can't run over its rows: count them with each i < n");
        return new BuildPass(system.Name, BuildPasses.PassThreads, BuildPasses.ParseAt(list.Size, start), null, [], start, start)
        {
            OverName = System.Text.RegularExpressions.Regex.IsMatch(list.Size, @"^\w+$") ? list.Size : null,
        };
    }

    /// <summary>
    /// A system over rows as a function taking its columns, every line where it was, and after its brace the pass's
    /// function: it reads the row, hands it over and writes back what the columns may change.
    /// </summary>
    private static string Rows(XsFile file, SystemItem system, RowDomain rows, string body)
    {
        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        string columns = string.Join(", ", rows.Columns.Select(column => $"{column.Access.ToString().ToLowerInvariant()} {column.Type} {column.Name}"));
        string row = rows.Row;
        var call = new StringBuilder($" void {system.Name}(uint {row}) {{");
        foreach (Column column in rows.Columns)
            call.Append($" {column.Type} {column.Name} = {rows.List}[{row}];");
        call.Append($" xanadu_{system.Name}({string.Join(", ", rows.Columns.Select(column => column.Name).Append(row))});");
        foreach (Column column in rows.Columns.Where(column => column.Access != Access.In))
            call.Append($" {rows.List}[{row}] = {column.Name};");
        return new StringBuilder($"void xanadu_{system.Name}({columns}, uint {row})").Append(Emit.Blank(header))
            .Append('{').Append(body).Append('}').Append(call).Append(" }").ToString();
    }

    /// <summary>
    /// A declaration with its attributes blanked, lines kept: the parser has read them into the item, and Slang (and
    /// the old path's reading) must not see them.
    /// </summary>
    private static string Bare(XsFile file, Item item)
    {
        int k = 0, depth = 0;
        while (file.Tokens[k].Start < item.At.Start)
            k++;
        while (k < file.Tokens.Count && (depth > 0 || file.Tokens[k].Is("[")))
        {
            depth += file.Tokens[k].Is("[") ? 1 : file.Tokens[k].Is("]") ? -1 : 0;
            k++;
        }

        int keyword = file.Tokens[k].Start;
        return Emit.Blank(file.Text[item.At.Start..keyword]) + file.Text[keyword..item.At.End];
    }

    /// <summary>A list (its rows), a resource (one row, read by its plain name), an inbox (the host's rows) or an outbox (rows the host reads back) as the plan's buffer.</summary>
    private BuildBuffer Buffer(Declaration declared, int start, int end, BuildConstants constants)
    {
        if (declared is ResourceItem resource)
            return new BuildBuffer(declared.Name, declared.Type, 1, false, start, end, Shared: resource.Shared, Stored: true);
        if (declared is OutboxItem { HostSized: true })
            return new BuildBuffer(declared.Name, declared.Type, 0, false, start, end, Reported: true);
        if (declared is OutboxItem { Size: null })
            return new BuildBuffer(declared.Name, declared.Type, 1, false, start, end, Stored: true, Reported: true);
        if (declared is InboxItem { Size: null })
            return new BuildBuffer(declared.Name, declared.Type, 0, false, start, end, Host: true);
        if (declared is InboxItem { Size: { } most } inbox)
        {
            BuildValue rows = BuildPasses.Evaluate(BuildPasses.ParseAt(most, start), start, constants.Of);
            return rows is { Whole: true, Long: >= 1 }
                ? new BuildBuffer(inbox.Name, inbox.Type, rows.Long, false, start, end, Host: true)
                : throw new XsError(Label(inbox), inbox.Line, $"an inbox holds a whole number of rows, at least 1 ({inbox.Name} has {rows})");
        }

        if (declared is ListItem { Size: null, History: null } sized)
            return new BuildBuffer(declared.Name, declared.Type, 0, false, start, end, Host: sized.Host);
        if (declared is ListItem { History: not null })
            return new BuildBuffer(declared.Name, declared.Type, 1, false, start, end);   // XsHistory.Lists sizes it from its source
        string written = declared is OutboxItem outbox ? outbox.Size! : ((ListItem)declared).Size!;
        BuildValue size = BuildPasses.Evaluate(BuildPasses.ParseAt(written, start), start, constants.Of);
        if (!size.Whole || size.Long < 1)
            throw new XsError(Label(declared), declared.Line, $"a list's size is a whole number of rows, at least 1 ({declared.Name} has {size})");
        return new BuildBuffer(declared.Name, declared.Type, size.Long, false, start, end, Shared: declared is ListItem { Shared: true } or OutboxItem { Shared: true }, Host: declared is ListItem { Host: true }, Cached: declared is ListItem { Cached: true },
            Reported: declared is OutboxItem);
    }

    /// <summary>
    /// A pixel system as the function a pixel pass calls, every line where it was. It runs over the item's box; a
    /// <paramref name="screen"/> image (shared) is the screen's, so its pixel is the screen's one under the box's.
    /// </summary>
    private static string Pixels(XsFile file, SystemItem system, PixelDomain pixels, bool screen, List<(Span, string)> values)
    {
        // The header up to the body's brace becomes the signature, padded to its height.
        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        var text = new StringBuilder($"void {system.Name}(ItemInput xanaduInput, Canvas xanaduCanvas)").Append(Emit.Blank(header));
        text.Append($"{{ Pixel {pixels.Pixel} = Pixel(group.pixel, xanaduCanvas, xanaduInput.uv, xanaduInput.pixel, xanaduInput.screenUv);");
        for (int k = 0; k + 2 < file.Tokens.Count; k++)
        {
            XSlang.Token row = file.Tokens[k];
            if (row.Start >= system.Body.Start && row.End <= system.Body.End && row.Text == pixels.Pixel
                && file.Tokens[k + 1].Is(".") && file.Tokens[k + 2].Text == "value" && !(k > 0 && file.Tokens[k - 1].Is(".")))
                values.Add((new Span(row.Start - system.Body.Start, file.Tokens[k + 2].End - system.Body.Start), screen ? $"{pixels.Image}[uint2({pixels.Pixel}.screenPixel)]" : $"{pixels.Image}[{pixels.Pixel}.at]"));
        }

        return text.Append(Emit.Replaced(system.Body.Of(file.Text), values)).Append('}').ToString();
    }

    /// <summary>
    /// A shared image is the frame's and a view the canvas again: both read at the screen's pixels, <c>px.screenPixel</c>.
    /// A <c>[Depth]</c> image is a hardware depth (<c>d32f</c>), starting at 1, the draws' own.
    /// </summary>
    private BuildImage Image(ImageItem image, int start, int end, BuildConstants constants)
    {
        if (image.Depth && image.Type != "float")
            throw new XsError(Label(image), image.Line, $"a [Depth] image holds one float a texel: [Depth] image float {image.Name};");
        if (image.Depth && (image.View || image.Life == XSlang.ImageLife.Shared))
            throw new XsError(Label(image), image.Line, $"{image.Name} is [Depth], the draws' own, so it isn't the frame's: not [Shared] or [View]");
        string format = image.Depth ? "d32f"
            : Texel.Of(image.Type, image.View ? "Compact" : image.Texel is { } texel ? char.ToUpperInvariant(texel[0]) + texel[1..] : null)?.Format
              ?? throw new XsError("", image.Line, $"an image holds {string.Join(", ", Texel.Types)}; not {image.Type}");
        float clear = image.Clear is { } written ? (float)BuildPasses.Evaluate(BuildPasses.ParseAt(written, start), start, constants.Of).Number : image.Depth ? 1 : 0;
        ImageLife life = image.Life switch
        {
            XSlang.ImageLife.Cached => ImageLife.Cached,
            XSlang.ImageLife.Kept => ImageLife.Kept,
            _ => ImageLife.Frame,
        };
        return new BuildImage(image.Name, format, image.Type, clear, start, end, life, Size: SizeOf(image, start, constants),
            Shared: image.Life == XSlang.ImageLife.Shared, View: image.View, Depth: image.Depth);
    }

    /// <summary>The box's (default), the box's scaled, or a fixed size.</summary>
    private ImageSize SizeOf(ImageItem image, int start, BuildConstants constants)
    {
        BuildValue Of(string written) => BuildPasses.Evaluate(BuildPasses.ParseAt(written, start), start, constants.Of);
        if (image.Scale is { } scale)
            return Of(scale) is { Number: > 0 } by
                ? new ImageSize(Scale: (float)by.Number)
                : throw new XsError(Label(image), image.Line, $"{image.Name} is the box's size times a number above 0, not {scale}");
        if (image is { Width: { } width, Height: { } height })
            return (Of(width), Of(height)) is ({ Whole: true, Long: >= 1 } w, { Whole: true, Long: >= 1 } h)
                ? new ImageSize(Width: (int)w.Long, Height: (int)h.Long)
                : throw new XsError(Label(image), image.Line, $"{image.Name}'s size is whole numbers of texels, at least 1 ({width}, {height})");
        return default;
    }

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
        UseItem use => $"the use {use.Name}",
        _ => "this",
    };
}

/// <summary>The plan's parts as a front end hands them to <see cref="StackBuild.From"/>, in place of reading the body's text.</summary>
/// <param name="Bundles">The library blocks it keeps (the world, its queries' lists); their lists are among <paramref name="Buffers"/>.</param>
public sealed record BuildParts(List<BuildBuffer> Buffers, List<BuildImage> Images, List<BuildPass> Passes, List<BuildStep> Steps, List<BuildBundle> Bundles);
