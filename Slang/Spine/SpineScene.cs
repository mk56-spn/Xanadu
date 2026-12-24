using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Scenes, prefabs and saving on the Spine (Docs/xslang/spine.md §9.4i, Docs/engine.md step 5). A plan with an indexed
/// <c>SceneId { uint scene; }</c> component gets a generated multi-threaded step (<see cref="Step"/>) and three built-in
/// channels with the host: <see cref="Inbox"/> carries requests and scene file chunks in, <see cref="Outbox"/> carries
/// save chunks and statuses out, and <see cref="RequestOutbox"/> carries gameplay asks (save, load, instance) out. A scene's
/// staging file, local-id map and save file image live in a scratch buffer the host sizes from the scene itself, never a
/// fixed cap. Save captures the whole file in its start frame into scratch and streams it in chunks of at most
/// <see cref="ChunkWords"/> words (each request asking for the chunk at a word offset, so a held world can serve the same
/// chunk again); load accepts the file in chunks across frames, validates it in parallel, then spawns and applies
/// entities in batches bounded by the world's caps. Every failure is a status 2 response with an <see cref="Error"/> code
/// and arguments, or a status 3 response asking the host to reserve more scratch. Games ask with
/// <see cref="OpSave"/>/<see cref="OpLoad"/>/<see cref="OpInstance"/> rows in <see cref="RequestOutbox"/> (the XSlang
/// intrinsic <c>sceneAsk</c>, which <c>engine.scene</c> wraps), naming files through
/// <c>scene Name = "path";</c> declarations.
/// </summary>
public static class SpineScene
{
    /// <summary>The component (by authored name) that puts an entity in a scene; its one field is the scene's id.</summary>
    public const string SceneComponent = "SceneId";

    /// <summary>The host-&gt;GPU channel: <c>uint</c> words of requests and scene file chunks.</summary>
    public const string Inbox = "spineSceneIn";

    /// <summary>The GPU-&gt;host channel: <c>uint</c> words of save chunks, statuses and errors.</summary>
    public const string Outbox = "spineSceneOut";

    /// <summary>The GPU-&gt;host channel: gameplay asks (<see cref="RequestWords"/> words each, a ring of <see cref="RequestMost"/>).</summary>
    public const string RequestOutbox = "spineSceneRequest";

    /// <summary>Words one save outbox message holds: the response header then a chunk of the file.</summary>
    public const int OutboxWords = 8192;

    /// <summary>Words of a response's fixed header: number, status, scene, then five status words (A..E).</summary>
    public const int ResponseHeaderWords = 8;

    /// <summary>Words of the file one save chunk carries at most; larger files are streamed over several responses.</summary>
    public const int ChunkWords = OutboxWords - ResponseHeaderWords;

    /// <summary>Words one gameplay ask row takes, and how many ask rows the ring holds before the host must read it.</summary>
    public const int RequestWords = 6, RequestMost = 32;

    /// <summary>Words the scene scratch keeps before its data area (its state; the GPU clears them on init and resize).</summary>
    public const int ScratchBase = 64;

    /// <summary>The most words one scene file may hold (512 MB): offsets and scratch sizes stay in 32-bit words.</summary>
    public const int MaxFileWords = 1 << 27;

    /// <summary>The operations carried by the inbox and ask outbox.</summary>
    public const uint OpSave = 1u, OpLoad = 2u, OpInstance = 3u, OpChunk = 4u, OpReset = 5u, OpSaveSeek = 6u, OpUnload = 7u, OpDeleteSlot = 8u;

    /// <summary>An ask's file with this bit is a saved game's slot, not a scene the plan declares.</summary>
    public const uint SlotBit = 1u << 31;

    /// <summary>
    /// An ask's file with this bit is one cell of a map: the declared scene's index in 6 bits, then its column and row in 12 each, both
    /// signed (<c>engine.map</c>'s <c>cellOf</c>). A cell's file is <c>&lt;path&gt;/&lt;column&gt;_&lt;row&gt;</c>.
    /// </summary>
    public const uint CellBit = 1u << 30;

    /// <summary>The index of the declared scene an ask's file is of, and the cell of it; null for a whole one.</summary>
    public static (uint File, (int Column, int Row)? Cell) FileOf(uint file) => (file & CellBit) == 0
        ? (file, null) : ((file >> 24) & 63u, ((int)(file << 8) >> 20, (int)(file << 20) >> 20));

    /// <summary>Slots a game has for saved games.</summary>
    public const int Slots = 32;

    /// <summary>The slot after them holds the player's settings (engine.settings).</summary>
    public const uint SettingsSlot = Slots;

    /// <summary>Response statuses: a save chunk with more to come, the last (or a load/instance completed), an error, or a request for more scratch.</summary>
    public const uint StatusMore = 0u, StatusOk = 1u, StatusError = 2u, StatusScratch = 3u;

    /// <summary>Error codes in an Error response's A word; its B..E words are code-specific arguments.</summary>
    public enum Error : uint
    {
        Format = 1,
        EntityLimit = 2,
        ParentDead = 3,
        TooBig = 4,
        Empty = 5,
        Busy = 6,
        BadChunk = 7,
        BadOffset = 8,
    }

    /// <summary>Detail codes in <see cref="Error.Format"/>'s B word; C word is the entity index and D the word in its record where known.</summary>
    public enum FormatError : uint
    {
        NotAScene = 1,
        Version = 2,
        TotalWords = 3,
        Header = 4,
        Offsets = 5,
        Record = 6,
        LocalId = 7,
        Link = 8,
        Bounds = 9,
        FieldWords = 10,
        ExtraWords = 11,
    }

    /// <summary>The generated step's name (hidden from the graph: starts <c>xanadu</c>).</summary>
    public const string Step = "xanaduScene";

    /// <summary>The file's magic <c>XSCN</c> as a word, its version, and the words before its offset table.</summary>
    public const uint FileMagic = 0x4E435358u, FileVersion = 2u;
    public const int FileHeaderWords = 7, HeaderWords = FileHeaderWords;

    /// <summary>Whether the plan declares the scene membership component of that name.</summary>
    internal static bool Present(SpineIr ir) => ir.Components.Any(c => Authored(ir, c.Name) == SceneComponent);

    /// <summary>
    /// <paramref name="ir"/> with the scene's channels and its generated step, when it
    /// declares an indexed <c>SceneId { uint scene; }</c>. A plan without one is returned unchanged.
    /// </summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        SpineComponent? scene = ir.Components.FirstOrDefault(c => Authored(ir, c.Name) == SceneComponent);
        if (scene is null)
        {
            if (ir.Scenes.Count > 0)
                throw new XsError("spine", 0, "scene declarations name scene files, which need an indexed SceneId { uint scene; } component (engine.scene)");
            CheckIntrinsics(ir, present: false);
            return ir;
        }
        if (scene.Index != ComponentIndexKind.Value || scene.IndexValueType != "uint" || scene.IndexField is null)
            throw new XsError(scene.SourceLabel, scene.Line,
                $"{SceneComponent} is the scene's membership component: declare it indexed component {SceneComponent} {{ uint scene; }}");
        if (ir.Inboxes.Any(i => i.Name == Inbox) || ir.Outboxes.Any(o => o.Name == Outbox) || ir.Outboxes.Any(o => o.Name == RequestOutbox))
            throw new XsError(scene.SourceLabel, scene.Line, $"{Inbox}, {Outbox} and {RequestOutbox} are the scene channels' names; the plan reserves them");
        CheckIntrinsics(ir, present: true);
        List<SpineLocalList> lists = [new(Step, "requests", "uint", "1")];
        return ir with
        {
            Inboxes = [.. ir.Inboxes, new SpineInbox(Inbox, "uint", null)],
            Outboxes =
            [
                .. ir.Outboxes,
                new SpineOutbox(Outbox, "uint", OutboxWords.ToString(), false),
                new SpineOutbox(RequestOutbox, "uint", (RequestMost * RequestWords).ToString(), false),
            ],
            Doll1Systems = [.. ir.Doll1Systems, new SpineDoll1System(Step, false, new GroupsDomain("1", "1024"), [], [], [], null, null, null,
                "_spineSceneStep(_tid.x);", [], lists, 0, "spine-scene")],
        };
    }

    private static void CheckIntrinsics(SpineIr ir, bool present)
    {
        foreach (SpineDoll1System sys in ir.Doll1Systems)
            Scan(sys.BodyText, sys.SourceLabel, sys.BodyLine, otherStage: false, present);
        foreach (SpineGeometrySystem sys in ir.GeometrySystems)
            Scan(sys.BodyText, sys.SourceLabel, sys.BodyLine, otherStage: true, present);
        foreach (SpineCornerSystem sys in ir.CornerSystems)
            Scan(sys.BodyText, sys.SourceLabel, sys.BodyLine, otherStage: true, present);
        foreach (SpineFragmentSystem sys in ir.FragmentSystems)
            Scan(sys.BodyText, sys.SourceLabel, sys.BodyLine, otherStage: true, present);
    }

    private static void Scan(string body, string label, int bodyLine, bool otherStage, bool present)
    {
        List<XsToken> tokens = Lexer.Read(body, label);
        for (int k = 0; k + 1 < tokens.Count; k++)
        {
            if (!tokens[k].IsWord || tokens[k].Text != "sceneAsk" || !tokens[k + 1].Is("("))
                continue;
            if (k > 0 && tokens[k - 1].Is("."))
                continue;
            const string call = "sceneAsk";
            if (!present)
                throw new XsError(label, SpineLines.At(tokens[k], bodyLine),
                    $"{call} needs a scene: declare an indexed SceneId {{ uint scene; }} component (engine.scene)");
            if (otherStage)
                throw new XsError(label, SpineLines.At(tokens[k], bodyLine), $"{call}: asking for a scene is a Doll 1 compute system's, not a fragment, geometry or corner system's");
        }
    }

    /// <summary>The author's name of a declaration (<c>SceneId</c> of its emitted name in a package).</summary>
    internal static string Authored(SpineIr ir, string emitted) =>
        ir.Names.TryGetValue(emitted, out PackageNameRef name) ? name.Name : emitted;

    /// <summary>The plan's saved kinds and layouts, by authored name.</summary>
    internal static SpineSavedLayout Layout(SpineIr ir, SpineSlots reflected, Func<string, string> show)
    {
        SpineSavedTypes types = SpineSavedTypes.Of(ir);
        List<SpineSavedField> Fields(string body, string label, int line, string kind) =>
            [.. SpineSavedFields.Read(body, label, line, kind, types).Select(leaf => new SpineSavedField(leaf.Name, leaf.Type))];

        List<SpineSavedKind> Components()
        {
            List<SpineSavedKind> list = [];
            foreach (SpineComponent c in ir.Components.Where(c => c.Saved))
            {
                string name = show(c.Name);
                SpineComponentSlot slot = reflected.Components.First(x => x.Name == c.Name);
                list.Add(new SpineSavedKind(name, slot.Kind, Fields(c.BodyText, c.SourceLabel, c.Line, $"component {name}")));
            }
            return list;
        }

        List<SpineSavedKind> Tags = [.. ir.Tags.Where(t => t.Saved).Select(t =>
        {
            string name = show(t.Name);
            SpineTagBit slot = reflected.Tags.First(x => x.Name == t.Name);
            return new SpineSavedKind(name, slot.Kind, []);
        })];

        List<SpineSavedKind> Relations()
        {
            List<SpineSavedKind> list = [];
            foreach (SpineRelation r in ir.Relations.Where(r => r.Saved))
            {
                string name = show(r.Name);
                SpineRelationSlot slot = reflected.Relations.First(x => x.Name == r.Name);
                list.Add(new SpineSavedKind(name, slot.Ordinal, Fields(r.BodyText, r.SourceLabel, r.Line, $"relation {name}"),
                    r.Key, show(r.KeyType)));
            }
            return list;
        }

        SpineComponent? scene = ir.Components.FirstOrDefault(c => Authored(ir, c.Name) == SceneComponent);
        SpineSavedKind? sceneId = null;
        if (scene is { } membership)
        {
            string name = show(membership.Name);
            SpineComponentSlot slot = reflected.Components.First(x => x.Name == membership.Name);
            sceneId = new SpineSavedKind(name, slot.Kind, Fields(membership.BodyText, membership.SourceLabel, membership.Line, $"component {name}"));
        }
        return new SpineSavedLayout(Components(), Tags, Relations(), sceneId);
    }

    /// <summary>Scratch words a load of a file of <paramref name="totalWords"/> words reserves (its state, its staging, and four words an entity: its id and its place in the tree's order).</summary>
    public static long LoadScratchWords(long totalWords) => ScratchBase + totalWords + totalWords / 2 + 16;

    /// <summary>The inbox words starting a save: the world computes the scene's offsets once and streams chunks in the outbox.</summary>
    public static uint[] RequestSave(uint number, uint sceneId, uint capacityWords) =>
        [number, OpSave, sceneId, 0u, capacityWords];

    /// <summary>The inbox words asking a streaming save to emit again from <paramref name="offset"/> (after a chunk was missed).</summary>
    public static uint[] RequestSaveSeek(uint number, uint offset) => [number, OpSaveSeek, offset, 0u, 0u];

    /// <summary>The inbox words starting a load or instance: the file's first chunk (at offset 0) and how many words follow.</summary>
    public static uint[] RequestLoad(uint number, uint op, uint sceneId, uint parent, uint totalWords, uint capacityWords, ReadOnlySpan<uint> chunk)
    {
        uint[] words = new uint[LoadHeadWords + chunk.Length];
        WriteLoad(words, number, op, sceneId, parent, totalWords, capacityWords, chunk);
        return words;
    }

    /// <summary>Words of a load's first message before the file's own, and of a further chunk's.</summary>
    public const int LoadHeadWords = 8, ChunkHeadWords = 4;

    /// <summary>The same, straight into the message.</summary>
    public static void WriteLoad(Span<uint> words, uint number, uint op, uint sceneId, uint parent, uint totalWords, uint capacityWords, ReadOnlySpan<uint> chunk)
    {
        ReadOnlySpan<uint> head = [number, op, sceneId, parent, totalWords, capacityWords, 0u, (uint)chunk.Length];
        head.CopyTo(words);
        chunk.CopyTo(words[LoadHeadWords..]);
    }

    /// <summary>The inbox words carrying more of a load's file at <paramref name="chunkOffset"/>.</summary>
    public static uint[] RequestChunk(uint number, uint chunkOffset, ReadOnlySpan<uint> chunk)
    {
        uint[] words = new uint[ChunkHeadWords + chunk.Length];
        WriteChunk(words, number, chunkOffset, chunk);
        return words;
    }

    /// <summary>The same, straight into the message.</summary>
    public static void WriteChunk(Span<uint> words, uint number, uint chunkOffset, ReadOnlySpan<uint> chunk)
    {
        ReadOnlySpan<uint> head = [number, OpChunk, chunkOffset, (uint)chunk.Length];
        head.CopyTo(words);
        chunk.CopyTo(words[ChunkHeadWords..]);
    }

    /// <summary>The inbox words clearing the scene step's load state (an aborted load).</summary>
    public static uint[] RequestReset() => [0u, OpReset];

    /// <summary>A parsed response header from the scene outbox.</summary>
    /// <param name="Number">The request number echoed.</param>
    /// <param name="Status">One of <see cref="StatusMore"/>, <see cref="StatusOk"/>, <see cref="StatusError"/>, <see cref="StatusScratch"/>.</param>
    /// <param name="SceneId">The scene id.</param>
    /// <param name="A">Save: total file words; Error: error code; Scratch: words needed.</param>
    /// <param name="B">Save: chunk word offset; Error: arg 0.</param>
    /// <param name="C">Save: chunk word count; Error: arg 1.</param>
    /// <param name="D">Save: entity count; Error: arg 2.</param>
    /// <param name="E">Save: 0; Error: arg 3.</param>
    public readonly record struct Response(uint Number, uint Status, uint SceneId, uint A, uint B, uint C, uint D, uint E)
    {
        public bool IsMore => Status == StatusMore;
        public bool Ok => Status == StatusOk;
        public bool IsError => Status == StatusError;
        public bool NeedsScratch => Status == StatusScratch;
    }

    /// <summary>The response header in an outbox's words; null when none or it is too short.</summary>
    public static Response? ResponseOf(ReadOnlySpan<uint> words) =>
        words.Length < ResponseHeaderWords
            ? null
            : new Response(words[0], words[1], words[2], words[3], words[4], words[5], words[6], words[7]);

    /// <summary>A gameplay ask row from the ask outbox: its number (from 1), operation, scene file index, scene id and value (a save's version, an instance's parent id).</summary>
    public readonly record struct Request(uint Number, uint Op, uint File, uint SceneId, uint Value);

    /// <summary>The ask rows in the ask outbox's words, skipping empty slots and zeroed rows, ascending by number.</summary>
    public static List<Request> RequestsOf(ReadOnlySpan<uint> words)
    {
        List<Request> requests = [];
        for (int at = 0; at + RequestWords <= words.Length; at += RequestWords)
        {
            uint number = words[at];
            if (number != 0u)
                requests.Add(new Request(number, words[at + 1], words[at + 2], words[at + 3], words[at + 4]));
        }
        requests.Sort((a, b) => a.Number.CompareTo(b.Number));
        return requests;
    }

    /// <summary>A clear, one-line description of an error response: what failed and with what arguments.</summary>
    public static string Describe(Response response)
    {
        if (!response.IsError)
            return response.Ok ? "ok" : $"status {response.Status}";
        Error code = (Error)response.A;
        return code switch
        {
            Error.Format => DescribeFormat(response),
            Error.EntityLimit => $"the scene has {response.B} entities; the world holds {response.C}",
            Error.ParentDead => $"the parent entity {response.B} isn't alive",
            Error.TooBig => $"the scene needs {response.B} words, more than a scene file may hold ({MaxFileWords})",
            Error.Empty => "the scene file is empty",
            Error.Busy => "another scene operation is already running",
            Error.BadChunk => $"unexpected chunk at word {response.C} (expected {response.B})",
            Error.BadOffset => $"chunk offset {response.B} is past the file's {response.C} words",
            _ => $"scene error code {response.A} ({response.B}, {response.C}, {response.D}, {response.E})",
        };
    }

    private static string DescribeFormat(Response response) => (FormatError)response.B switch
    {
        FormatError.NotAScene => "not a scene file (no XSCN at its start)",
        FormatError.Version => $"scene version {response.C} isn't supported (this reader takes {FileVersion})",
        FormatError.TotalWords => $"truncated: says {response.C} words, but {response.D} arrived",
        FormatError.Header => "the file header is too short",
        FormatError.Offsets => $"the entity offset table is wrong (entry {response.C}: {response.D}, expected {response.E})",
        FormatError.Record => $"entity {response.C + 1}'s record is malformed at word {response.D}",
        FormatError.LocalId => $"entity {response.C + 1}'s record says its local id is wrong (word {response.D})",
        FormatError.Link => $"entity {response.C + 1} links past the end of the scene (word {response.D})",
        FormatError.Bounds => $"entity {response.C + 1}'s record runs past its end (word {response.D})",
        FormatError.FieldWords => $"entity {response.C + 1} has a field of the wrong word count (word {response.D})",
        FormatError.ExtraWords => $"entity {response.C + 1} has extra words after its record (word {response.D})",
        _ => $"scene file format error {response.B} (entity {response.C + 1}, word {response.D})",
    };
}
