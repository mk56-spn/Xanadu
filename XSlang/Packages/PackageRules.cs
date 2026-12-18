using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>
/// ReadPackages (Grammar: package.xsp): assigns every file its module and package, every top-level declaration its
/// emitted name and package visibility, checks the package graph is acyclic and that every <c>use</c> names a module of
/// the package or one its manifest lists. Problems are reported on the item or file they are in.
/// </summary>
internal sealed class ReadPackages(IReadOnlyList<PackageManifest> manifests, PackageState state) : QuerySystem<SourceText, Label>
{
    private readonly IReadOnlyList<PackageManifest> _manifests = manifests;
    private readonly PackageState _state = state;

    protected override void OnUpdate()
    {
        Entity[] files = [.. Analysis.Each(Query).OrderBy(file => file.Id)];
        if (files.Length == 0)
            return;
        var byName = new Dictionary<string, PackageManifest>(StringComparer.Ordinal);
        foreach (PackageManifest manifest in _manifests)
        {
            if (!byName.TryAdd(manifest.Name, manifest))
                ReportFile(files[0], $"package {manifest.Name} is declared twice", manifest.Line);
        }

        CheckGraph(files[0], byName);
        var moduleFiles = new Dictionary<string, (Entity File, string Package, int Line)>(StringComparer.Ordinal);
        foreach (Entity file in files)
        {
            Item? module = null;
            foreach (Entity entity in Analysis.Items(file))
                if (entity.GetComponent<Parsed>().Item is ModuleItem found) { module = found; break; }
            string moduleName = module is ModuleItem m ? m.Name : "";
            string package = FindPackage(moduleName, byName);
            _state.Files[file.Id] = new PackageState.FileInfo(package, moduleName);
            if (moduleName.Length > 0 && !moduleFiles.TryAdd(moduleName, (file, package, module!.Line)))
                ReportFile(file, $"module {moduleName} is declared by two files", module!.Line);
        }

        var symbols = new Dictionary<string, List<(Entity Item, PackageState.DeclInfo Decl)>>(StringComparer.Ordinal);
        var own = new Dictionary<string, List<(string Name, string Package, Entity Item, int Line)>>(StringComparer.Ordinal);
        foreach (Entity file in files)
        {
            PackageState.FileInfo fileInfo = _state.Files[file.Id];
            foreach (Entity entity in Analysis.Items(file))
            {
                Item item = entity.GetComponent<Parsed>().Item;
                if (Describe(item) is not { } described)
                    continue;
                (string name, string kind) = described;
                string emitted = fileInfo.Package.Length > 0 ? PackageManifests.Mangle(fileInfo.Package, name) : name;
                var decl = new PackageState.DeclInfo(name, fileInfo.Package, fileInfo.Module, emitted, kind, item.Exported);
                _state.Decls[entity.Id] = decl;
                if (fileInfo.Package.Length == 0)
                    continue;
                string key = fileInfo.Package + "\0" + name;
                if (!own.TryGetValue(key, out var same))
                    own[key] = same = [];
                same.Add((name, fileInfo.Package, entity, item.Line));
                if (!symbols.TryGetValue(fileInfo.Module, out var list))
                    symbols[fileInfo.Module] = list = [];
                list.Add((entity, decl));
            }
        }
        // Slang helpers may overload (same name, other parameters); Slang itself reports a true redefinition.
        foreach (var same in own.Values.Where(same => !same.All(d => d.Item.GetComponent<Parsed>().Item is SlangItem)))
            foreach ((string name, string package, Entity item, int line) in same.Skip(1))
                Analysis.Report(item, $"{name} is declared twice in package {package}", line);

        foreach (Entity file in files)
        {
            PackageState.FileInfo fileInfo = _state.Files[file.Id];
            if (fileInfo.Package.Length == 0 || fileInfo.Module.Length == 0)
                continue;
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Entity entity in Analysis.Items(file))
            {
                if (entity.GetComponent<Parsed>().Item is not ImportItem import)
                    continue;
                if (!moduleFiles.TryGetValue(import.Module, out var target))
                {
                    Analysis.Report(entity, $"use {import.Module}: module {import.Module} isn't part of this program", import.Line);
                    continue;
                }
                if (target.Package != fileInfo.Package && byName.TryGetValue(fileInfo.Package, out PackageManifest? manifest)
                    && !manifest.Uses.Contains(target.Package))
                    Analysis.Report(entity, $"use {import.Module}: package {fileInfo.Package} doesn't declare a dependency on {target.Package} (add {target.Package} to package.xsp)", import.Line);
                if (import.Alias is { } alias && !aliases.TryAdd(alias, import.Module))
                    Analysis.Report(entity, $"alias {alias} is used twice in this file", import.Line);
            }
        }
    }

    private static void ReportFile(Entity file, string text, int line) =>
        Analysis.Report(file, [new XsError(file.GetComponent<Label>().Value, line, text)]);

    /// <summary>The package whose name is the longest prefix of <paramref name="module"/>; empty when none is.</summary>
    internal static string FindPackage(string module, IReadOnlyDictionary<string, PackageManifest> manifests)
    {
        string best = "";
        foreach (string name in manifests.Keys)
            if (PackageManifests.Owns(name, module) && name.Length > best.Length)
                best = name;
        return best;
    }

    /// <summary>The declaration's name and kind when the item is a top-level declaration; null for imports, modules and uses.</summary>
    internal static (string Name, string Kind)? Describe(Item item) => item switch
    {
        ComponentItem c => (c.Name, "component"),
        TagItem t => (t.Name, "tag"),
        EventItem e => (e.Name, "event"),
        RelationItem r => (r.Name, "relation"),
        SystemItem s => (s.Name, "system"),
        UniformItem u => (u.Name, "uniform"),
        TextureItem t => (t.Name, "texture"),
        SoundItem s => (s.Name, "sound"),
        SceneItem s => (s.Name, "scene"),
        StringItem s => (s.Name, "string"),
        PoolItem p => (p.Name, "pool"),
        InboxItem i => (i.Name, "inbox"),
        OutboxItem o => (o.Name, "outbox"),
        Declaration d => (d.Name, "declaration"),
        SlangItem { Name: { } name } => (name, "helper"),
        _ => null,
    };

    private void CheckGraph(Entity reportAt, IReadOnlyDictionary<string, PackageManifest> byName)
    {
        foreach (PackageManifest manifest in _manifests)
            foreach (string dep in manifest.Uses)
                if (!byName.ContainsKey(dep))
                    ReportFile(reportAt, $"package {manifest.Name} uses {dep}, which has no package manifest", manifest.Line);
        var done = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();
        var onPath = new HashSet<string>(StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        void Visit(PackageManifest manifest)
        {
            if (!onPath.Add(manifest.Name))
                return;
            path.Add(manifest.Name);
            foreach (string dep in manifest.Uses)
            {
                if (!byName.TryGetValue(dep, out PackageManifest? next))
                    continue;
                int at = path.IndexOf(dep);
                if (at >= 0)
                {
                    string cycle = string.Join(" -> ", path[at..].Append(dep));
                    string key = string.Join("|", path[at..].OrderBy(n => n, StringComparer.Ordinal));
                    if (reported.Add(key))
                        ReportFile(reportAt, $"package dependency cycle: {cycle}", manifest.Line);
                    continue;
                }
                Visit(next);
            }
            path.RemoveAt(path.Count - 1);
            onPath.Remove(manifest.Name);
            done.Add(manifest.Name);
        }

        foreach (PackageManifest manifest in _manifests)
            if (!done.Contains(manifest.Name))
                Visit(manifest);
    }
}
