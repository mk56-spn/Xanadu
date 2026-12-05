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
internal sealed class XsBuild(XsProgram program, string owner)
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
    private readonly Dictionary<SystemItem, (UseItem Use, int At)> _blockRuns = [];

    /// <summary>The images each draw merges into; none for one into the frame.</summary>
    private readonly Dictionary<SystemItem, string[]> _targets = [];

    /// <summary>The lowered body so far.</summary>
    public StringBuilder Out => _out;

    /// <summary>The world groups its systems run in, in order; set by <see cref="Finish"/>.</summary>
    public GraphGroup[] Groups { get; private set; } = [];

    /// <summary>Whether the program declares or runs anything: a graph, not a lone shade.</summary>
    public bool Graphs => program.Items.Any(item => item is not (SlangItem or UniformItem));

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
            BuildStep step = !system.Draws ? XsCompute.Call(system, pass, at)
                : new BuildDraw(at, pass, targets.Length == 0 ? [BuildDraw.Frame] : [.. targets.Select(target => _images.FindIndex(image => image.Name == target))]);
            return XsCompute.When(step, system.When, at);
        }

        List<SystemItem> ordered = Ordered();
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

    /// <summary>
    /// The systems, each after every system writing what it reads (its domain's image is a write, <c>reads</c> are reads;
    /// <c>writes</c> are writes) and after the ones its <c>after</c> names, the rest in the order written. Two writers of
    /// one thing need an <c>after</c> between them (directly or through others); a loop is an error.
    /// </summary>
    private List<SystemItem> Ordered()
    {
        // The compiler's own systems (Checks.Reserved) first: they clear and roll what the frame's systems add to.
        SystemItem[] systems = [.. _systems.Select(entry => entry.System).OrderBy(system => !Checks.IsReserved(system.Name))];
        IEnumerable<string> Writes(SystemItem system) => (system.Own is { } own ? system.Writes.Append(own) : system.Writes).Concat(XsWorld.Columns(system).Writes);
        IEnumerable<string> Reads(SystemItem system) => (system.Drawn is { } drawn ? system.Reads.Append(drawn) : system.Reads)
            .Concat(XsWorld.Columns(system).Reads).Concat(system.LaunchedBy is { } commands ? [commands] : []);
        foreach (SystemItem system in systems)
        {
            if (system.After.FirstOrDefault(name => systems.All(other => other.Name != name)) is { } unknown)
                throw new XsError(Label(system), system.Line, $"{system.Name} runs after {unknown}, which isn't a system of the stack");
        }

        // Whether system comes after other by hand: other named in its after, or in the after of one it comes after.
        bool Behind(SystemItem system, SystemItem other, HashSet<SystemItem> seen) => seen.Add(system)
            && system.After.Any(name => name == other.Name || systems.Where(named => named.Name == name).Any(named => Behind(named, other, seen)));
        // A system waits on the systems it comes after, and on writers of what it reads or writes unless it goes first
        // by hand: a reader put before a writer with after reads what that writer will change. Systems one block
        // launches never wait on each other: the GPU runs one of them. The world's groups run first in the frame.
        bool Waits(SystemItem system, SystemItem other) => system.Group is null && other.Group is not null
            || (system.Group is null) == (other.Group is null) && Data(system, other);
        bool Data(SystemItem system, SystemItem other) => (system.LaunchedBy is null || system.LaunchedBy != other.LaunchedBy) && (Behind(system, other, [])
            || (Writes(other).Intersect(Reads(system).Concat(system.Writes)).Any() && !Behind(other, system, [])));
        List<SystemItem> ordered = [];
        HashSet<SystemItem> placed = [];
        while (ordered.Count < systems.Length)
        {
            SystemItem? next = systems.FirstOrDefault(system => !placed.Contains(system)
                && !systems.Any(other => other != system && !placed.Contains(other) && Waits(system, other)));
            if (next is null)
            {
                SystemItem stuck = systems.First(system => !placed.Contains(system));
                if (systems.FirstOrDefault(other => other != stuck && !placed.Contains(other) && !Behind(stuck, other, []) && !Behind(other, stuck, [])
                    && Writes(other).Intersect(stuck.Writes).Any()) is { } rival)
                    throw new XsError(Label(stuck), stuck.Line,
                        $"{stuck.Name} and {rival.Name} both write {Writes(rival).Intersect(stuck.Writes).First()}: say which goes first with after");
                throw new XsError(Label(stuck), stuck.Line, $"{stuck.Name} waits on a system that waits on it: what they read and write makes a loop");
            }

            ordered.Add(next);
            placed.Add(next);
        }

        return ordered;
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

        if (declared is ListItem { Size: null, History: null })
            return new BuildBuffer(declared.Name, declared.Type, 0, false, start, end);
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

    /// <summary>A shared image is the frame's and a view the canvas again: both read at the screen's pixels, <c>px.screenPixel</c>.</summary>
    private BuildImage Image(ImageItem image, int start, int end, BuildConstants constants) => new(image.Name,
        Texel.Of(image.Type, image.View ? "Compact" : image.Texel is { } texel ? char.ToUpperInvariant(texel[0]) + texel[1..] : null)?.Format ?? throw new XsError("", image.Line, $"an image holds {string.Join(", ", Texel.Types)}; not {image.Type}"),
        image.Type, image.Clear is { } clear ? (float)BuildPasses.Evaluate(BuildPasses.ParseAt(clear, start), start, constants.Of).Number : 0, start, end, image.Life switch
        {
            XSlang.ImageLife.Cached => ImageLife.Cached,
            XSlang.ImageLife.Kept => ImageLife.Kept,
            _ => ImageLife.Frame,
        }, Size: SizeOf(image, start, constants), Shared: image.Life == XSlang.ImageLife.Shared, View: image.View);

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
