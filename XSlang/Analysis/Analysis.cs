using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>
/// A stack read into an ECS (Docs/xslang/analysis.md): a file entity per file, word and item entities under each, and
/// layers of systems that add what they find, one layer after another. Reading the layers below is reading what the
/// compiler checks, in order. Every problem is an entity, so all of them are found, not only the first.
/// </summary>
public sealed class Analysis
{
    public EntityStore Store { get; } = new();

    /// <summary>The package layer's data when the analysis ran for package manifests.</summary>
    internal PackageState? PackageState { get; }

    private enum Mode { Scoped, Compile, Full, Package }

    private Analysis(IEnumerable<(string Label, string Text)> files, Mode mode, IReadOnlyList<PackageManifest>? packages = null)
    {
        foreach (var (label, text) in files)
            Store.CreateEntity(new Label(label), new SourceText(text));

        var root = new SystemRoot(Store)
        {
            new SystemGroup("Lex") { new SplitWords() },
            new SystemGroup("Parse") { new ReadItems() },
            new SystemGroup("Bodies") { new ReadScopes(), new ReadFixtures(), new ReadLocals() },
        };
        if (mode == Mode.Package)
        {
            PackageState = new PackageState();
            root.Add(new SystemGroup("Packages") { new ReadPackages(packages ?? [], PackageState), new ResolvePackages(PackageState) });
        }
        if (mode is Mode.Compile or Mode.Full)
        {
            root.Add(new SystemGroup("Resolve") { new ResolveUses(), new ResolveMembers(), new NamedArguments(), new ReadAccess() });
            root.Add(new SystemGroup("Lint")
            {
                // What attributes say
                new AttributesFitTheirKind(),
                new KeptOneWay(),
                new AttributesTakeValues(),
                new HistoryListIsSourceSized(),
                new HostSizedListIsOwn(),
                new SharedOutboxIsSized(),
                new ViewIsPlain(),
                new ImageSizedOneWay(),
                new UniformValueIsAnAttribute(),
                new StencilIsAMode(),

                // What a stack declares
                new DeclaredOnce(),
                new EventNamesAreNotChangeEvents(),
                new HistoryNamesAnImage(),
                new RelationKeyIsAField(),
                new IndexedComponentIsOneField(),

                // What a system says it touches
                new AccessNamesADeclaration(),
                new InboxesAreRead(),
                new ViewsAreRead(),
                new DomainIsDeclared(),
                new QueryDomainIsAQuery(),
                new ValueFilterNamesAnIndexedComponent(),

                // How a system is run
                new LaunchedByCommands(),
                new PickedSystemsArePlain(),
                new RepeatIsOverNumbers(),
                new HostCopiesAreDraws(),
                new GroupsDontDraw(),

                // What a body holds
                new EmitOnlyInDoll1(),
                new EmitNamesAnEvent(),
                new EachRelationNamesARelation(),
                new MergeInAFragment(),
            });
        }

        if (mode == Mode.Full)
        {
            root.Add(new SystemGroup("Fade")
            {
                new NeverUsed(),
                new NeverRead(),
                new NeverGiven(),
            });
            root.Add(new SystemGroup("Paint") { new PaintWords() });
        }

        root.Update(default);
    }

    /// <summary>These files (label, text), analysed with all editor layers (Fade and Paint included).</summary>
    public static Analysis Of(IEnumerable<(string Label, string Text)> files) => new(files, Mode.Full);

    /// <summary>These files analysed for compilation: Lex, Parse, Bodies, Resolve, and Lint only (no editor Fade/Paint).</summary>
    public static Analysis Compile(IEnumerable<(string Label, string Text)> files) => new(files, Mode.Compile);

    /// <summary>These files read through Bodies only: their words, items and scopes, nothing resolved or checked.</summary>
    public static Analysis Scoped(IEnumerable<(string Label, string Text)> files) => new(files, Mode.Scoped);

    /// <summary>These files analysed for a package manifest, resolving names under the package rules only (no lint).</summary>
    public static Analysis Package(IEnumerable<(string Label, string Text)> files, IReadOnlyList<PackageManifest> packages) =>
        new(files, Mode.Package, packages);

    /// <summary>True when analysis produced at least one error.</summary>
    public bool HasErrors => Problems.Any();

    /// <summary>The file entities, in the order given.</summary>
    public IEnumerable<Entity> Files => Each(Store.Query<Label, SourceText>()).OrderBy(file => file.Id);

    /// <summary>Every problem, in the order found (layer by layer, file by file), worded as the compiler throws them.</summary>
    public IEnumerable<XsError> Problems =>
        Each(Store.Query<Problem>()).OrderBy(problem => problem.Id).Select(problem =>
        {
            Problem found = problem.GetComponent<Problem>();
            return new XsError(problem.Parent.GetComponent<Label>().Value, found.Line, found.Text);
        });

    /// <summary>The typed program the back end reads: each file's tokens and items, in order.</summary>
    public XsProgram Program => new([.. Files.Select(file => new XsFile(
        file.GetComponent<Label>().Value,
        file.GetComponent<SourceText>().Value,
        [.. Words(file).Select(word => word.GetComponent<Lexeme>().Token)],
        [.. Items(file).Select(item => item.GetComponent<Parsed>().Item)]))]);

    /// <summary>The program, or the first problem thrown.</summary>
    public XsProgram Compiled => Problems.FirstOrDefault() is { } problem ? throw problem : Program;

    /// <summary>A file's word entities, in order.</summary>
    public static Entity[] Words(Entity file) => [.. file.ChildEntities.Where(child => child.HasComponent<Lexeme>())];

    /// <summary>The word <paramref name="by"/> places from <paramref name="word"/> in its file; null (<c>IsNull</c>) past either end.</summary>
    internal static Entity Beside(Entity word, int by)
    {
        int at = word.GetComponent<Lexeme>().Index + by;
        ChildEntities words = word.Parent.ChildEntities;
        return at >= 0 && at < words.Count && words[at] is var beside && beside.HasComponent<Lexeme>() ? beside : default;
    }

    /// <summary>A file's item entities, in order.</summary>
    internal static Entity[] Items(Entity file) => [.. file.ChildEntities.Where(child => child.HasComponent<Parsed>())];

    /// <summary>A query's entities, collected so a system can change them while it walks.</summary>
    internal static List<Entity> Each<T>(ArchetypeQuery<T> query) where T : struct, IComponent
    {
        var found = new List<Entity>();
        query.EachEntity(new Collect<T>(query.Store, found));
        return found;
    }

    /// <inheritdoc cref="Each{T}"/>
    internal static List<Entity> Each<T1, T2>(ArchetypeQuery<T1, T2> query) where T1 : struct, IComponent where T2 : struct, IComponent
    {
        var found = new List<Entity>();
        query.EachEntity(new Collect<T1, T2>(query.Store, found));
        return found;
    }

    /// <summary>Problems found reading a file, each an entity under it.</summary>
    internal static void Report(Entity file, IEnumerable<XsError> problems)
    {
        foreach (XsError problem in problems)
            file.AddChild(file.Store.CreateEntity(new Problem(problem.Problem, problem.Line), Tags.Get<Severity.Error>()));
    }

    /// <summary>A problem about an item (or a word), under its file.</summary>
    internal static void Report(Entity about, string text, int line)
    {
        Entity problem = about.Store.CreateEntity(new Problem(text, line), new About(about), Tags.Get<Severity.Error>());
        about.Parent.AddChild(problem);
    }

    private readonly record struct Collect<T>(EntityStore Store, List<Entity> Found) : IEachEntity<T> where T : struct, IComponent
    {
        public void Execute(ref T _, int id) => Found.Add(Store.GetEntityById(id));
    }

    private readonly record struct Collect<T1, T2>(EntityStore Store, List<Entity> Found) : IEachEntity<T1, T2>
        where T1 : struct, IComponent where T2 : struct, IComponent
    {
        public void Execute(ref T1 _, ref T2 __, int id) => Found.Add(Store.GetEntityById(id));
    }
}
