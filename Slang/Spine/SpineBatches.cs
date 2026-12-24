using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Xanadu.Slang.Spine;

/// <summary>
/// How a plan's entries compile (Docs/xslang/spine.md §9.6): each is looked up by what it reaches of the plan's
/// declarations (<see cref="SpineParts"/>), and those not found compile many to a Slang request, a request holding only
/// what its entries reach. An edit so compiles again only the entries that reach what it changed, and a library's
/// entries, compiled for one plan, are every plan's: what is kept has the plan's numbers open (<see cref="SpineLink"/>).
/// </summary>
internal sealed class SpineBatches
{
    /// <summary>One entry not found in the cache: where its code goes, and what it reaches.</summary>
    private sealed record Missing(int Job, int At, SpineSlangCodegen.EmittedEntry Entry, SpineParts.Reach Reach, string Optimisation, string? Cached);

    /// <summary>The entry that has every declaration no other reaches read and checked.</summary>
    private const string RestEntry = "_spine_rest";

    /// <summary>What a request costs beside its entries, in characters of code (<see cref="SpineParts.Reach.Weight"/>): Slang reads and checks what they share.</summary>
    private const double Shared = 60_000;

    /// <summary>
    /// The entries a Slang session of its own is worth, as <see cref="SpineParts.Reach.Weight"/> counts them: some 1.5 s
    /// of compiling, where making the session takes a third of one.
    /// </summary>
    private const double Session = 2_000_000;

    private readonly SpineParts _parts;
    private readonly SpineLink _link;
    private readonly string _imports, _libraryKey;
    private readonly string? _library;

    public SpineBatches(SpineSlangCodegen.EmittedModule emitted, IReadOnlyList<string> imports, SpineLibrary.Prepared library)
    {
        using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span("c#: cut the plan's Slang");
        _library = library.Folder;
        _link = emitted.Link;
        _libraryKey = library.Folder is { } folder ? Path.GetFileName(folder) : "";
        _imports = string.Concat(imports.Prepend(SpineLibrary.Ambient).Distinct().Select(i => $"import {i};\n"));
        _parts = new SpineParts([emitted.Runtime, .. emitted.Units.SelectMany(u => new[] { u.Declarations, u.Functions }), emitted.Tools, emitted.Plan]);
    }

    /// <summary>One stage's entries to compile, their optimisation, and what is done to each entry's SPIR-V as soon as it is there.</summary>
    public sealed record Job(IReadOnlyList<SpineSlangCodegen.EmittedEntry> Entries, Func<SpineSlangCodegen.EmittedEntry, CompiledShader, CompiledShader>? Finish = null,
        string? Optimisation = null)
    {
        internal CompiledShader Finished(int at, byte[] spirv)
        {
            var shader = new CompiledShader(spirv, [], 0, [], 0);
            return Finish is null ? shader : Finish(Entries[at], shader);
        }
    }

    /// <summary>Every job's entries, each job's results in its order; and what no entry reaches is checked with them.</summary>
    public CompiledShader[][] Compile(params Job[] jobs)
    {
        var rest = new SpineSlangCodegen.EmittedEntry(RestEntry, "compute", $"[shader(\"compute\")] [numthreads(1, 1, 1)] void {RestEntry}() {{}}\n", RestEntry, -1);
        jobs = [.. jobs.Select(j => j with { Entries = _parts.Open(j.Entries) })];
        jobs = [.. jobs.Select(j => j with { Entries = [.. j.Entries.Select(e => e.EntryPoint == SpineSlangCodegen.InitEntry ? e with { Suffix = _parts.Setup(e.Suffix) } : e)] })];
        return Compile([.. jobs, new Job([rest])], checkRest: true)[..^1];
    }

    /// <summary>Entries over the plan's declarations and more of their own (a fused run's prelude).</summary>
    public CompiledShader[] CompileWith(string prelude, Job job)
    {
        _parts.Add(prelude);
        return Compile([job with { Entries = _parts.Open(job.Entries) }], checkRest: false)[0];
    }

    private CompiledShader[][] Compile(Job[] jobs, bool checkRest)
    {
        var results = jobs.Select(j => new CompiledShader[j.Entries.Count]).ToArray();
        var missing = new List<Missing>();
        var reached = new List<SpineParts.Reach>();
        using (Xanadu.Core.Diagnostics.LaunchTrace.Span("c#: find the plan's entries in the cache"))
        {
            for (int j = 0; j < jobs.Length; j++)
            {
                string optimisation = jobs[j].Optimisation ?? SlangCache.Optimisation;
                for (int k = 0; k < jobs[j].Entries.Count; k++)
                {
                    SpineSlangCodegen.EmittedEntry entry = jobs[j].Entries[k];
                    SpineParts.Reach reach = checkRest && j == jobs.Length - 1 ? _parts.Rest(reached) : _parts.Of(entry.Suffix, entry.Name);
                    reached.Add(reach);
                    string? cached = SlangCache.PlainPath($"{_libraryKey}\n{_imports}\n{reach.Key}", entry.Stage, optimisation);
                    if (SlangCache.LoadPlain(cached) is { } spirv)
                        results[j][k] = jobs[j].Finished(k, _link.Settled(spirv));
                    else
                        missing.Add(new Missing(j, k, entry, reach, optimisation, cached));
                }
            }
        }

        CompileProgress? progress = CompileProgress.Current;
        List<List<Missing>> requests = Requests(missing);
        progress?.Begin("Compiling", missing.Select(Part));
        try
        {
            // The longest first, each taken as a session comes free: entries differ in cost a hundredfold.
            Parallel.ForEach(Partitioner.Create(requests, EnumerablePartitionerOptions.NoBuffering),
                new ParallelOptions { MaxDegreeOfParallelism = Sessions(missing), CancellationToken = progress?.Stop ?? default }, request =>
                {
                    Compile(request, jobs, results);
                    foreach (Missing done in request)
                        progress?.Done(Part(done));
                });
        }
        catch (AggregateException ae)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ae.Flatten().InnerExceptions[0]);
        }
        return results;
    }

    private static string Part(Missing missing) => missing.Entry.Name.Length > 0 ? missing.Entry.Name : missing.Entry.EntryPoint;

    /// <summary>How many requests compile at once: a launch leaves the other cores to the driver, which builds what the cache already held.</summary>
    private static int Sessions(List<Missing> missing) =>
        (int)Math.Clamp(missing.Sum(m => m.Reach.Weight) / Session, 2, Math.Max(2, SlangNative.MostSessions));

    /// <summary>Entries compiled alike, cut in the plan's order (neighbours reach much the same) into requests of a fair share each; the longest request first.</summary>
    private static List<List<Missing>> Requests(List<Missing> missing)
    {
        var requests = new List<List<Missing>>();
        double share = Math.Max(Shared * 4, missing.Sum(m => m.Reach.Weight) / (SlangNative.MostSessions * 4));
        foreach (IGrouping<string, Missing> alike in missing.GroupBy(m => m.Optimisation))
        {
            double held = share;
            foreach (Missing m in alike)
            {
                if (held + m.Reach.Weight > share)
                {
                    requests.Add([]);
                    held = 0;
                }
                requests[^1].Add(m);
                held += m.Reach.Weight;
            }
        }
        return [.. requests.OrderByDescending(r => r.Sum(m => m.Reach.Weight))];
    }

    private void Compile(List<Missing> request, Job[] jobs, CompiledShader[][] results)
    {
        var text = new StringBuilder(_imports).Append(_parts.Text(request.Select(m => m.Reach)));
        List<string> args = ["-target", "spirv", request[0].Optimisation];
        foreach (Missing m in request)
        {
            text.AppendLine(m.Entry.Suffix);
            args.AddRange(["-entry", m.Entry.EntryPoint, "-stage", m.Entry.Stage]);
        }
        if (_library is not null)
            args.AddRange(["-I", _library]);
        byte[][] compiled = SlangNative.CompileEntries(args, request.Count, text.ToString(), "batch.slang", wantReflection: false, out _);
        for (int i = 0; i < request.Count; i++)
        {
            SlangCache.StorePlain(request[i].Cached, compiled[i]);
            results[request[i].Job][request[i].At] = jobs[request[i].Job].Finished(request[i].At, _link.Settled(compiled[i]));
        }
    }
}
