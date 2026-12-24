using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Disk cache for whole compiled <see cref="SpinePlan"/>s under <see cref="SlangShaders.CacheFolder"/>.
/// Keyed by input sources, library hash, flags, and compiler assembly MVIDs so any source, library, or
/// compiler change invalidates automatically while warm launches skip XSlang lowering, Slang cache walks,
/// SPIR-V patching, and access scans entirely.
/// </summary>
internal static class SpinePlanCache
{
    private const uint Magic = 0x504E5053; // "SPNP"
    private const uint Version = 25;

    private static readonly string CompilerIds =
        $"{typeof(SpineBackend).Module.ModuleVersionId:N}|{typeof(SpineCompiler).Module.ModuleVersionId:N}";

    public static string? KeyPath(IReadOnlyList<(string Label, string Text)> files, string? libraryPath, bool guardLoops, bool fuse,
        IReadOnlyList<PackageManifest>? packages = null, bool frames = false)
    {
        if (SlangShaders.CacheFolder is not { } root)
            return null;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string s) => sha.AppendData(Encoding.UTF8.GetBytes(s + "\0"));
        Add($"v{Version}|{CompilerIds}|{SlangCache.Optimisation}|{guardLoops}|{fuse}|{frames}|{libraryPath ?? ""}|{SlangCache.LibraryHash}");
        foreach (PackageManifest manifest in packages ?? [])
        {
            Add("package " + manifest.Name);
            foreach (string dep in manifest.Uses)
                Add(" " + dep);
        }
        foreach ((string label, string text) in files)
        {
            Add(label);
            Add(text);
        }
        string hex = Convert.ToHexString(sha.GetHashAndReset())[..32].ToLowerInvariant();
        return Path.Combine(root, "spine_plans", hex + ".bin");
    }

    public static SpinePlan? TryLoad(string? path)
    {
        if (path is null || BakedFiles.Read(path) is not { } kept)
            return null;
        using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span("c#: spine plan cache hit");
        try
        {
            using var r = new BinaryReader(new MemoryStream(kept), Encoding.UTF8);
            if (r.ReadUInt32() != Magic || r.ReadUInt32() != Version)
                return null;
            return ReadPlan(r);
        }
        catch
        {
            return null;
        }
    }

    public static void Store(string? path, SpinePlan plan)
    {
        if (path is null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            using (var fs = File.Create(tmp))
            using (var w = new BinaryWriter(fs, Encoding.UTF8))
            {
                w.Write(Magic);
                w.Write(Version);
                WritePlan(w, plan);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Non-fatal: cache write failure only costs a cold compile next launch.
        }
    }

    private static void WritePlan(BinaryWriter w, SpinePlan p)
    {
        w.Write(p.BdaSlotCount);
        w.Write(p.FrameArenaBytes);
        w.Write(p.WorldEntities);
        w.Write(p.CpuEntities);
        WriteWorld(w, p.World);
        WriteList(w, p.Components, WriteComponent);
        WriteList(w, p.Tags, SpinePlanCacheKinds.WriteTag);
        WriteList(w, p.Prefabs, SpinePlanCacheKinds.WritePrefab);
        WriteList(w, p.Inboxes, WriteInbox);
        WriteList(w, p.Outboxes, WriteOutbox);
        WriteList(w, p.Lists, WriteLocalList);
        WriteList(w, p.Events, WriteEvent);
        WriteList(w, p.Indexes, WriteIndex);
        WriteList(w, p.Scalars, WriteScalar);
        w.Write(p.ScalarBytes);
        WriteList(w, p.SurfacePools, WriteSurfacePool);
        WriteList(w, p.Buffers, WriteBuffer);
        WriteList(w, p.Doll1Steps, WriteDoll1);
        WriteList(w, p.Shaders.Geometry, WriteGeometry);
        WriteList(w, p.Shaders.Corners, WriteCorner);
        WriteList(w, p.Shaders.Fragments, WriteFragment);
        WriteList(w, p.Shaders.Pairs, (bw, pair) => { bw.Write(pair.Source); bw.Write(pair.Fragment); });
        WriteRuntime(w, p.Runtime);
        WriteShader(w, p.Playback);
        WriteList(w, p.LoopSites, SpinePlanCacheMarks.Write);
        WriteList(w, p.AssertSites, SpinePlanCacheMarks.Write);
        WriteList(w, p.BoundsSites, SpinePlanCacheMarks.Write);
        WriteList(w, p.Sounds, (bw, s) => bw.Write(s));
        WriteList(w, p.Relations, WriteRelation);
        SpinePlanCacheSaved.Write(w, p.Saved);
        w.Write(p.Modules.Count);
        foreach (string module in p.Modules) w.Write(module);
        WriteStrings(w, p.SceneFiles); w.Write(p.StepRate);
        w.Write(p.SceneScratchSlot);
        w.Write(p.Uses.Count);
        foreach ((string k, SpineUses u) in p.Uses)
        {
            w.Write(k);
            w.Write(u.Module);
            WriteStrings(w, u.Reads);
            WriteStrings(w, u.Writes);
        }
        WriteList(w, p.Fused, WriteFused);
        WriteList(w, p.Warnings, SpinePlanCacheMarks.Write);
    }

    private static SpinePlan ReadPlan(BinaryReader r)
    {
        int bda = r.ReadInt32(), arena = r.ReadInt32(), worldE = r.ReadInt32(), cpuE = r.ReadInt32();
        SpineWorldLayout world = ReadWorld(r);
        SpineComponentSlot[] components = ReadList(r, ReadComponent);
        SpineTagBit[] tags = ReadList(r, SpinePlanCacheKinds.ReadTag);
        SpinePrefabSlot[] prefabs = ReadList(r, SpinePlanCacheKinds.ReadPrefab);
        SpineInboxSlot[] inboxes = ReadList(r, ReadInbox);
        SpineOutboxSlot[] outboxes = ReadList(r, ReadOutbox);
        SpineListSlot[] lists = ReadList(r, ReadLocalList);
        SpineEventSlot[] events = ReadList(r, ReadEvent);
        SpineIndexSlot[] indexes = ReadList(r, ReadIndex);
        SpineScalarSlot[] scalars = ReadList(r, ReadScalar);
        int scalarBytes = r.ReadInt32();
        SpineSurfacePool[] surfaces = ReadList(r, ReadSurfacePool);
        SpineBufferSlot[] buffers = ReadList(r, ReadBuffer);
        Doll1Step[] steps = SpineSameCode.Shared(ReadList(r, ReadDoll1));
        GeometryShaderEntry[] geom = ReadList(r, ReadGeometry);
        CornerShaderEntry[] corners = ReadList(r, ReadCorner);
        FragmentShaderEntry[] frags = ReadList(r, ReadFragment);
        SpinePair[] pairs = ReadList(r, br => new SpinePair(br.ReadInt32(), br.ReadInt32()));
        SpineRuntimeShaders runtime = ReadRuntime(r);
        CompiledShader playback = ReadShader(r);
        SpineSite[] loops = ReadList(r, SpinePlanCacheMarks.ReadSite);
        SpineSite[] asserts = ReadList(r, SpinePlanCacheMarks.ReadSite);
        SpineSite[] bounds = ReadList(r, SpinePlanCacheMarks.ReadSite);
        string[] sounds = ReadList(r, br => br.ReadString());
        SpineRelationSlot[] relations = ReadList(r, ReadRelation);
        SpineSavedLayout saved = SpinePlanCacheSaved.Read(r);
        int moduleCount = r.ReadInt32();
        string[] modules = new string[moduleCount];
        for (int i = 0; i < moduleCount; i++) modules[i] = r.ReadString();
        string[] sceneFiles = ReadStrings(r); int stepRate = r.ReadInt32();
        int sceneScratchSlot = r.ReadInt32();
        int usesCount = r.ReadInt32();
        var uses = new Dictionary<string, SpineUses>(usesCount, StringComparer.Ordinal);
        for (int i = 0; i < usesCount; i++)
            uses[r.ReadString()] = new SpineUses(r.ReadString(), ReadStrings(r), ReadStrings(r));
        SpineFusedRun[] fused = ReadList(r, ReadFused);
        XsError[] warnings = ReadList(r, SpinePlanCacheMarks.ReadWarning);

        return new SpinePlan(bda, arena, worldE, cpuE, world, components, tags, inboxes, outboxes, lists,
            events, indexes, scalars, scalarBytes, surfaces, buffers, steps,
            new ShaderRegistry(geom, corners, frags, pairs), runtime, playback)
        {
            Prefabs = prefabs,
            LoopSites = loops,
            AssertSites = asserts,
            BoundsSites = bounds,
            Sounds = sounds,
            Relations = relations,
            Saved = saved,
            Modules = modules,
            SceneFiles = sceneFiles, StepRate = stepRate,
            SceneScratchSlot = sceneScratchSlot,
            Uses = uses,
            Fused = fused,
            Warnings = warnings,
        };
    }

    private static void WriteWorld(BinaryWriter w, SpineWorldLayout x)
    {
        w.Write(x.Ids); w.Write(x.CpuIds); w.Write(x.Components); w.Write(x.Kinds - x.Components);
        w.Write(x.Queries); w.Write(x.Archetypes); w.Write(x.Commands); w.Write(x.ValueBytes); w.Write(x.PoolBytes); WriteInts(w, [.. x.Notes.Codes]);
    }

    private static SpineWorldLayout ReadWorld(BinaryReader r) =>
        new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
            r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt64(), new SpineRowNotes(ReadInts(r)));

    private static void WriteComponent(BinaryWriter w, SpineComponentSlot c)
    {
        w.Write(c.Name); w.Write(c.Kind); w.Write(c.Stride);
        SpinePlanCacheFields.Write(w, c.Fields);
        WriteOpt(w, c.Module); w.Write((int)c.Index); WriteOpt(w, c.IndexField); WriteOpt(w, c.IndexValueType); w.Write(c.Uncompared);
    }

    private static SpineComponentSlot ReadComponent(BinaryReader r)
    {
        string name = r.ReadString(); int kind = r.ReadInt32(), stride = r.ReadInt32();
        return new(name, kind, stride, SpinePlanCacheFields.Read(r), ReadOpt(r), (ComponentIndexKind)r.ReadInt32(), ReadOpt(r), ReadOpt(r), r.ReadBoolean());
    }


    private static void WriteInbox(BinaryWriter w, SpineInboxSlot x) { w.Write(x.Name); w.Write(x.Type); w.Write(x.BdaSlot); w.Write(x.Stride); w.Write(x.CountIndex); }
    private static SpineInboxSlot ReadInbox(BinaryReader r) => new(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    private static void WriteOutbox(BinaryWriter w, SpineOutboxSlot x) { w.Write(x.Name); w.Write(x.Type); w.Write(x.BdaSlot); w.Write(x.Stride); w.Write(x.Capacity); w.Write(x.HostSized); }
    private static SpineOutboxSlot ReadOutbox(BinaryReader r) => new(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean());

    private static void WriteLocalList(BinaryWriter w, SpineListSlot x) { w.Write(x.Name); w.Write(x.Type); w.Write(x.BdaSlot); w.Write(x.Stride); w.Write(x.Capacity); w.Write(x.PerIds?.Ids ?? 0); w.Write(x.PerIds?.Rows ?? 0); SpinePlanCacheFields.Write(w, x.Fields); }
    private static SpineListSlot ReadLocalList(BinaryReader r) =>
        new SpineListSlot(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32())
        {
            PerIds = (r.ReadInt32(), r.ReadInt32()) is var (ids, rows) && ids > 0 ? new XSlang.Compiler.SpineRowsPerIds(ids, rows) : null,
            Fields = SpinePlanCacheFields.Read(r),
        };

    private static void WriteEvent(BinaryWriter w, SpineEventSlot x)
    {
        w.Write(x.Name); w.Write(x.BdaSlot); w.Write(x.OrderBdaSlot); w.Write(x.CountBdaSlot); w.Write(x.Stride); w.Write(x.Capacity);
        w.Write(x.SortSize); w.Write(x.Consumed); WriteOpt(w, x.Code); w.Write(x.Change.HasValue ? (int)x.Change.Value : -1);
        w.Write(x.SubjectKind ?? uint.MaxValue); WriteOpt(w, x.Subject); SpinePlanCacheFields.Write(w, x.Fields); WriteOpt(w, x.Module);
    }

    private static SpineEventSlot ReadEvent(BinaryReader r)
    {
        string name = r.ReadString();
        int bda = r.ReadInt32(), ord = r.ReadInt32(), cnt = r.ReadInt32(), stride = r.ReadInt32(), cap = r.ReadInt32(), sort = r.ReadInt32();
        bool consumed = r.ReadBoolean();
        string? code = ReadOpt(r);
        int ch = r.ReadInt32();
        return new SpineEventSlot(name, bda, ord, cnt, stride, cap, sort, consumed, code, ch < 0 ? null : (ChangeEventKind)ch, r.ReadUInt32() is var kind && kind == uint.MaxValue ? null : kind, ReadOpt(r))
            { Fields = SpinePlanCacheFields.Read(r), Module = ReadOpt(r) };
    }

    private static void WriteIndex(BinaryWriter w, SpineIndexSlot x)
    {
        w.Write(x.Name); w.Write((int)x.Kind); w.Write(x.ValueType); w.Write(x.ComponentKind);
        w.Write(x.EntriesBdaSlot); w.Write(x.ValuesBdaSlot); w.Write(x.MetaBdaSlot); w.Write(x.Capacity);
        w.Write(x.SortBdaSlot); w.Write(x.CountsBdaSlot);
    }

    private static SpineIndexSlot ReadIndex(BinaryReader r) =>
        new(r.ReadString(), (ComponentIndexKind)r.ReadInt32(), r.ReadString(), r.ReadInt32(),
            r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());

    private static void WriteScalar(BinaryWriter w, SpineScalarSlot x)
    {
        w.Write(x.Name); w.Write(x.Type); w.Write(x.Offset); w.Write(x.Size);
        w.Write(x.Default.X); w.Write(x.Default.Y); w.Write(x.Default.Z); w.Write(x.Default.W);
        w.Write(x.Options is not null);
        if (x.Options is not null) WriteStrings(w, x.Options);
    }

    private static SpineScalarSlot ReadScalar(BinaryReader r) =>
        new(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32(),
            new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
            r.ReadBoolean() ? ReadStrings(r) : null);

    private static void WriteSurfacePool(BinaryWriter w, SpineSurfacePool x)
    {
        w.Write(x.Name); w.Write(x.Count); w.Write(x.Format); w.Write(x.Width); w.Write(x.Height);
        w.Write(x.ScreenSized); w.Write(x.Mips); w.Write(x.DepthStencil); w.Write((int)x.Life); w.Write(x.History); w.Write(x.Cached);
        w.Write(x.After is not null);
        if (x.After is not null) WriteList(w, x.After, (bw, s) => bw.Write(s));
    }

    private static SpineSurfacePool ReadSurfacePool(BinaryReader r) =>
        new(r.ReadString(), r.ReadInt32(), r.ReadString(), r.ReadInt32(), r.ReadInt32(),
            r.ReadBoolean(), r.ReadInt32(), r.ReadBoolean(), (PoolLife)r.ReadInt32(), r.ReadBoolean(), r.ReadBoolean(),
            r.ReadBoolean() ? ReadList(r, br => br.ReadString()) : null);

    private static void WriteBuffer(BinaryWriter w, SpineBufferSlot x)
    {
        w.Write(x.Name); w.Write(x.Type); w.Write(x.BdaSlot); w.Write(x.Stride); w.Write(x.Count); w.Write(x.Rows);
        WriteOpt(w, x.File); WriteOpt(w, x.Asset); SpinePlanCacheFields.Write(w, x.Fields); w.Write(x.Scratch); w.Write(x.Uncompared); WriteOpt(w, x.CountBuffer);
    }

    private static SpineBufferSlot ReadBuffer(BinaryReader r) =>
        new SpineBufferSlot(r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), ReadOpt(r), ReadOpt(r))
            { Fields = SpinePlanCacheFields.Read(r), Scratch = r.ReadBoolean(), Uncompared = r.ReadBoolean(), CountBuffer = ReadOpt(r) };

    private static void WriteDoll1(BinaryWriter w, Doll1Step s)
    {
        w.Write(s.Name); w.Write(s.Index); WriteShader(w, s.Shader);
        w.Write(s.Args is not null); if (s.Args is not null) WriteShader(w, s.Args);
        w.Write(s.GroupSizeX); w.Write(s.GroupSizeY); w.Write(s.Rounds); w.Write(s.DirectX); w.Write(s.DirectY);
        WriteInts(w, s.ReadsSlots); WriteInts(w, s.WritesSlots);
        WriteAccess(w, s.Sync);
        w.Write(s.ArgsSync is not null); if (s.ArgsSync is not null) WriteAccess(w, s.ArgsSync);
        w.Write(s.Batched); w.Write(s.Fusable); w.Write(s.Prewritten);
        w.Write(s.Start is not null); if (s.Start is { } start) WriteOpt(w, start.Module);
        WriteOpt(w, s.Path); w.Write(s.FirstRound); w.Write(s.Query); w.Write(s.InStep);
    }

    private static Doll1Step ReadDoll1(BinaryReader r) =>
        new(r.ReadString(), r.ReadInt32(), ReadShader(r), r.ReadBoolean() ? ReadShader(r) : null,
            r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32(), r.ReadUInt32(),
            ReadInts(r), ReadInts(r), ReadAccess(r), r.ReadBoolean() ? ReadAccess(r) : null, r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean(),
            r.ReadBoolean() ? new SpineStart(ReadOpt(r)) : null, ReadOpt(r)) { FirstRound = r.ReadUInt32(), Query = r.ReadInt32(), InStep = r.ReadBoolean() };

    private static void WriteGeometry(BinaryWriter w, GeometryShaderEntry g)
    {
        w.Write(g.Id); w.Write(g.Name); WriteShader(w, g.Shader); w.Write(g.Fragment);
        WriteOpt(w, g.EmitsVarying); w.Write(g.MaxVertices); w.Write(g.MaxTriangles);
    }

    private static GeometryShaderEntry ReadGeometry(BinaryReader r) =>
        new(r.ReadInt32(), r.ReadString(), ReadShader(r), r.ReadInt32(), ReadOpt(r), r.ReadInt32(), r.ReadInt32());

    private static void WriteCorner(BinaryWriter w, CornerShaderEntry c) { w.Write(c.Source); w.Write(c.Name); WriteShader(w, c.Shader); }
    private static CornerShaderEntry ReadCorner(BinaryReader r) => new(r.ReadInt32(), r.ReadString(), ReadShader(r));

    private static void WriteFragment(BinaryWriter w, FragmentShaderEntry f)
    {
        w.Write(f.Id); w.Write(f.Name); WriteShader(w, f.Shader); WriteOpt(w, f.PrimaryComponent); WriteOpt(w, f.PrimaryTag);
        w.Write(f.ReadsBackdrop); w.Write(f.Opaque); w.Write(f.OrderDepth); w.Write((int)f.Stencil);
        WriteList(w, f.Merges, (bw, m) => { bw.Write(m.TargetExpr); bw.Write((int)m.Blend); bw.Write(m.ColorSlot); });
    }

    private static FragmentShaderEntry ReadFragment(BinaryReader r) =>
        new(r.ReadInt32(), r.ReadString(), ReadShader(r), ReadOpt(r), ReadOpt(r),
            r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean(), (SpineStencilMode)r.ReadInt32(),
            ReadList(r, br => new SpineMergeTarget(br.ReadString(), (MergeBlend)br.ReadInt32(), br.ReadInt32())));

    private static void WriteRuntime(BinaryWriter w, SpineRuntimeShaders s)
    {
        WriteShader(w, s.Init); WriteShader(w, s.Carry); WriteShader(w, s.PrepArgs); WriteShader(w, s.Prep);
        WriteShader(w, s.Sort); WriteShader(w, s.QuadVertex); WriteShader(w, s.ArgsAll);
        w.Write(s.BatchedArgs); w.Write(s.FramedArgs);
        WriteShader(w, s.BackdropFirst); WriteShader(w, s.BackdropDown); WriteShader(w, s.Upload);
    }

    private static SpineRuntimeShaders ReadRuntime(BinaryReader r) =>
        new(ReadShader(r), ReadShader(r), ReadShader(r), ReadShader(r), ReadShader(r), ReadShader(r), ReadShader(r),
            r.ReadInt32(), r.ReadInt32(), ReadShader(r), ReadShader(r), ReadShader(r));

    private static void WriteRelation(BinaryWriter w, SpineRelationSlot x)
    {
        w.Write(x.Name); w.Write(x.Ordinal); w.Write(x.Key); w.Write(x.KeyType);
        w.Write(x.RowsBdaSlot); w.Write(x.SpareBdaSlot); w.Write(x.WorkBdaSlot);
        w.Write(x.Stride); w.Write(x.Capacity);
        SpinePlanCacheFields.Write(w, x.Fields);
        SpinePlanCacheFields.Write(w, x.Leaves);
    }

    private static SpineRelationSlot ReadRelation(BinaryReader r)
    {
        SpineRelationSlot slot = new(r.ReadString(), r.ReadInt32(), r.ReadString(), r.ReadString(),
            r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        return slot with { Fields = SpinePlanCacheFields.Read(r), Leaves = SpinePlanCacheFields.Read(r) };
    }


    private static void WriteFused(BinaryWriter w, SpineFusedRun f) { w.Write(f.Start); w.Write(f.Count); WriteShader(w, f.Shader); WriteInts(w, f.Ahead); }
    private static SpineFusedRun ReadFused(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32(), ReadShader(r), ReadInts(r));

    private static void WriteAccess(BinaryWriter w, SpineAccess a) { WriteInts(w, a.Reads); WriteInts(w, a.Writes); }
    private static SpineAccess ReadAccess(BinaryReader r) => new(ReadInts(r), ReadInts(r));

    private static void WriteShader(BinaryWriter w, CompiledShader s)
    {
        w.Write(s.Spirv.Length);
        w.Write(s.Spirv);
    }

    private static CompiledShader ReadShader(BinaryReader r) =>
        new(r.ReadBytes(r.ReadInt32()), [], 0, [], 0);

    private static void WriteOpt(BinaryWriter w, string? s) { w.Write(s is not null); if (s is not null) w.Write(s); }
    private static string? ReadOpt(BinaryReader r) => r.ReadBoolean() ? r.ReadString() : null;

    private static void WriteInts(BinaryWriter w, int[] a) { w.Write(a.Length); foreach (int v in a) w.Write(v); }
    private static int[] ReadInts(BinaryReader r) { int n = r.ReadInt32(); var a = new int[n]; for (int i = 0; i < n; i++) a[i] = r.ReadInt32(); return a; }

    private static void WriteStrings(BinaryWriter w, System.Collections.Generic.IEnumerable<string> a) { var list = new System.Collections.Generic.List<string>(a); w.Write(list.Count); foreach (string v in list) w.Write(v); }
    private static string[] ReadStrings(BinaryReader r) { int n = r.ReadInt32(); var a = new string[n]; for (int i = 0; i < n; i++) a[i] = r.ReadString(); return a; }

    private static void WriteList<T>(BinaryWriter w, IReadOnlyList<T> items, Action<BinaryWriter, T> write) { w.Write(items.Count); for (int i = 0; i < items.Count; i++) write(w, items[i]); }
    private static T[] ReadList<T>(BinaryReader r, Func<BinaryReader, T> read) { int n = r.ReadInt32(); var a = new T[n]; for (int i = 0; i < n; i++) a[i] = read(r); return a; }
}
