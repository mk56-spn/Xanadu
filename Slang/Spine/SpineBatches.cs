using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// How a plan's entries compile (Docs/xslang/spine.md §2.1): the modules built first (<see cref="SpineUnitModules"/>),
/// then a batch per unit and stage importing the runtime, the unit, the units it uses, the tools and the link, keyed by
/// those modules and the link numbers they own. The plan's own passes (and the base unit's systems) compile in one more
/// batch over every unit's declarations. An edit so misses only the batches of the units it reaches, and the plan's
/// only when it changes a declaration.
/// </summary>
internal sealed class SpineBatches
{
    /// <summary>A batch's shared text (imports, and the plan's declarations for the plan's) and its cache key.</summary>
    private sealed record Shared(string Text, string Key);

    private readonly Dictionary<int, Shared> _shared = [];
    private Shared _fused = new("", "");
    private readonly string? _library;
    private readonly string _reflectionFolder;

    private SpineBatches(string? library, string reflectionFolder)
    {
        _library = library;
        _reflectionFolder = reflectionFolder;
    }

    /// <summary>Builds the plan's modules (those the store lacks) and lays out its batches.</summary>
    public static SpineBatches Prepare(SpineSlangCodegen.EmittedModule emitted, SpineOwners owners, IReadOnlyList<string> imports,
        SpineLibrary.Prepared library, string reflectionFolder)
    {
        var batches = new SpineBatches(library.Folder, reflectionFolder);
        var modules = new SpineUnitModules(library.Folder is { } folder ? Path.GetFileName(folder) : "");
        string libraryImports = (library.HasAmbient ? Import(SpineLibrary.Ambient) : "") + string.Concat(imports.Select(i => $"import {i};\n"));
        string Import(string name) => $"import {name};\n";

        string runtime = modules.Add("spine_rt", emitted.Runtime, 0);
        IReadOnlyList<SpineUnits.Unit> order = owners.Units.Order;
        // Two modules a unit: its declarations (importing those of the units it uses), then its functions (importing
        // its declarations and everything of the units it uses). Each module's level is one past its imports'.
        // A part with nothing in it (a stack's own file is often a line of uses) makes no module.
        var declarations = new string?[order.Count];
        var functions = new string?[order.Count];
        var declarationLevel = new int[order.Count];
        var functionLevel = new int[order.Count];
        string Imports(IEnumerable<string?> names) => string.Concat(names.OfType<string>().Select(Import));
        for (int u = 0; u < order.Count; u++)
        {
            IReadOnlyList<int> uses = order[u].Closure;
            string name = "su_" + Safe(order[u].Name);
            declarationLevel[u] = 1 + uses.Select(d => declarationLevel[d]).DefaultIfEmpty(0).Max();
            if (!string.IsNullOrWhiteSpace(emitted.Units[u].Declarations))
                declarations[u] = modules.Add(name + "_d", Import(runtime) + Imports(uses.Select(d => declarations[d])) + libraryImports
                    + emitted.Units[u].Declarations, declarationLevel[u]);
            functionLevel[u] = 1 + uses.Select(d => functionLevel[d]).Append(declarationLevel[u]).Max();
            if (!string.IsNullOrWhiteSpace(emitted.Units[u].Functions))
                functions[u] = modules.Add(name, Import(runtime) + Imports(uses.SelectMany(d => (string?[])[declarations[d], functions[d]]))
                    + Imports([declarations[u]]) + libraryImports + emitted.Units[u].Functions, functionLevel[u]);
        }
        string tools = modules.Add("spine_tools", Import(runtime) + libraryImports + emitted.Tools, 1);
        string link = modules.Add("spine_link", emitted.Link.Exports(), 0);
        modules.Build(library.Folder);

        // A unit's batch: its modules' names hold their keys; the link numbers its modules own are the rest of its key.
        for (int u = 1; u < order.Count; u++)
        {
            List<int> reach = [.. order[u].Closure, u];
            string imported = Import(runtime) + Imports(reach.SelectMany(d => (string?[])[declarations[d], functions[d]])) + Import(tools) + libraryImports;
            string values = emitted.Link.Values([SpineLink.Runtime, SpineLink.Tools, .. reach]);
            batches._shared[u] = new Shared(imported + Import(link), SlangCache.HashText($"{imported}\n{values}"));
        }

        // The plan's batch sees every unit's declarations but only the base unit's functions (its systems compile here),
        // so an edit to what only a unit's systems read leaves the plan's passes as they were.
        string all = Import(runtime) + Imports(declarations) + Imports([functions[0]]) + Import(tools) + libraryImports;
        string every = emitted.Link.Values([SpineLink.Runtime, SpineLink.Plan, SpineLink.Tools, .. Enumerable.Range(0, order.Count)]);
        string plan = all + Import(link) + emitted.Plan;
        batches._shared[SpineLink.Plan] = new Shared(plan, SlangCache.HashText($"{all}\n{emitted.Plan}\n{every}"));
        // Fused runs inline systems from any unit, so they also import every unit's functions.
        string allFused = Import(runtime) + Imports(declarations) + Imports(functions) + Import(tools) + libraryImports;
        batches._fused = new Shared(allFused + Import(link) + emitted.Plan, SlangCache.HashText($"{allFused}\n{emitted.Plan}\n{every}"));
        return batches;
    }

    /// <summary>One stage's entries to compile: their sampler space and optimisation.</summary>
    public sealed record Job(IReadOnlyList<SpineSlangCodegen.EmittedEntry> Entries, int SamplerSpace, string? Optimisation = null);

    /// <summary>
    /// Every job's entries, all batches at once; each job's results in its order. A unit's entries compiled alike go in one
    /// batch, whatever their stage: Slang reads and checks a batch's shared text again for each, most of a small one's time.
    /// </summary>
    public CompiledShader[][] Compile(params Job[] jobs)
    {
        var results = jobs.Select(j => new CompiledShader[j.Entries.Count]).ToArray();
        var work = Enumerable.Range(0, jobs.Length)
            .SelectMany(j => Enumerable.Range(0, jobs[j].Entries.Count).Select(k => (Job: j, At: k)))
            .GroupBy(e => (jobs[e.Job].Entries[e.At].Unit, jobs[e.Job].SamplerSpace, Optimisation: jobs[e.Job].Optimisation ?? SlangCache.Optimisation))
            .Select(g => (g.Key, Entries: g.ToList()))
            .ToList();
        try
        {
            System.Threading.Tasks.Parallel.ForEach(work, w =>
            {
                CompiledShader[] compiled = Batch(_shared[w.Key.Unit], [.. w.Entries.Select(e => jobs[e.Job].Entries[e.At])], w.Key.SamplerSpace, w.Key.Optimisation);
                for (int k = 0; k < w.Entries.Count; k++)
                    results[w.Entries[k].Job][w.Entries[k].At] = compiled[k];
            });
        }
        catch (AggregateException ae)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ae.Flatten().InnerExceptions[0]);
        }
        return results;
    }

    /// <summary>Entries over the plan's batch with more shared text (a fused run's prelude), keyed by it too.</summary>
    public CompiledShader[] CompileWithPlan(string prelude, IReadOnlyList<SpineSlangCodegen.EmittedEntry> entries) =>
        Batch(new Shared(_fused.Text + "\n" + prelude, SlangCache.HashText($"{_fused.Key}\n{prelude}")), entries, 0, null);

    private CompiledShader[] Batch(Shared shared, IReadOnlyList<SpineSlangCodegen.EmittedEntry> entries, int samplerSpace, string? optimisation)
    {
        if (entries.Count == 0)
            return [];
        return SlangBatch.Compile(
            shared.Text,
            [.. entries.Select(e => (e.EntryPoint, e.Stage, e.Suffix))],
            samplerSpace,
            uniformSpace: 3,
            defines: [],
            bindGlobals: false,
            _reflectionFolder,
            moduleFolder: _ => SpineUnitModules.Store,
            libraryPath: _library,
            addSlangTicks: _ => { },
            wrapSingle: false,
            needReflection: false,
            optimisation: optimisation ?? SlangCache.Optimisation,
            sharedKey: shared.Key);
    }

    /// <summary>A unit's name as part of a Slang module's: letters, digits and underscores.</summary>
    private static string Safe(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name.ToLowerInvariant())
            sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        return sb.ToString();
    }
}
