using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The shared header's scene part (<see cref="SpineScene"/>): the scratch and state words, the string matchers, the
/// parallel save and load helpers, the ask intrinsics' helpers and the generated step that reads the inbox, answers
/// requests and advances a load across frames. Empty for a plan without a <c>SceneId</c> component.
/// </summary>
internal static class SpineSceneHeader
{
    internal const int Threads = 1024;

    // Scratch state words (before ScratchBase).
    internal const int StPhase = 0, StNumber = 1, StOp = 2, StScene = 3, StParent = 4, StTotal = 5, StReceived = 6,
        StEntityCount = 7, StFileScene = 8, StEffective = 9, StSpawn = 10, StApply = 11, StCapacity = 12, StError = 13, StMapOffset = 14,
        StSaveNum = 15, StSaveScene = 16, StSaveTotal = 17, StSaveN = 18, StSaveCursor = 19, StSaveIds = 20;

    /// <summary>What the scene intrinsics lower to (<see cref="SpineSceneCalls"/>): a system calling one compiles with the plan's batch.</summary>
    internal const string RequestPrefix = "_spineSceneRequest";

    internal const uint PhaseReceive = 1u, PhaseSpawn = 2u, PhaseApply = 3u, PhaseSave = 4u;

    public static string Emit(SpineSlots slots)
    {
        SpineSceneCode? code = slots.Scene;
        if (code is null)
            return "";
        var sb = new StringBuilder(16384);
        sb.AppendLine("// Scenes, prefabs and saving (SpineScene): scratch, matchers, ask helpers and the generated scene step.");
        sb.AppendLine($$"""
            uint* _spineSceneScratch() { {{SpineAbi.SlotAddr(slots.SceneScratchSlot)}} return (uint*)_a; }
            static const uint SC_ST_PHASE = {{StPhase}}u, SC_ST_NUM = {{StNumber}}u, SC_ST_OP = {{StOp}}u, SC_ST_SCENE = {{StScene}}u;
            static const uint SC_ST_PARENT = {{StParent}}u, SC_ST_TOTAL = {{StTotal}}u, SC_ST_RECEIVED = {{StReceived}}u;
            static const uint SC_ST_EC = {{StEntityCount}}u, SC_ST_FILESCENE = {{StFileScene}}u, SC_ST_EFFECTIVE = {{StEffective}}u;
            static const uint SC_ST_SPAWN = {{StSpawn}}u, SC_ST_APPLY = {{StApply}}u, SC_ST_CAP = {{StCapacity}}u, SC_ST_ERR = {{StError}}u, SC_ST_MAP = {{StMapOffset}}u;
            static const uint SC_ST_SAVE_NUM = {{StSaveNum}}u, SC_ST_SAVE_SCENE = {{StSaveScene}}u, SC_ST_SAVE_TOTAL = {{StSaveTotal}}u;
            static const uint SC_ST_SAVE_N = {{StSaveN}}u, SC_ST_SAVE_CURSOR = {{StSaveCursor}}u, SC_ST_SAVE_IDS = {{StSaveIds}}u;
            static const uint SC_PHASE_RECEIVE = {{PhaseReceive}}u, SC_PHASE_SPAWN = {{PhaseSpawn}}u, SC_PHASE_APPLY = {{PhaseApply}}u, SC_PHASE_SAVE = {{PhaseSave}}u;
            static const uint SC_SCRATCH_BASE = {{SpineScene.ScratchBase}}u, SC_THREADS = {{Threads}}u;
            static const uint SC_OP_SAVE = {{SpineScene.OpSave}}u, SC_OP_LOAD = {{SpineScene.OpLoad}}u, SC_OP_INSTANCE = {{SpineScene.OpInstance}}u;
            static const uint SC_OP_CHUNK = {{SpineScene.OpChunk}}u, SC_OP_RESET = {{SpineScene.OpReset}}u, SC_OP_SAVESEEK = {{SpineScene.OpSaveSeek}}u;
            static const uint SC_STATUS_MORE = {{SpineScene.StatusMore}}u, SC_STATUS_OK = {{SpineScene.StatusOk}}u;
            static const uint SC_STATUS_ERROR = {{SpineScene.StatusError}}u, SC_STATUS_SCRATCH = {{SpineScene.StatusScratch}}u;
            static const uint SC_ERR_FORMAT = {{(uint)SpineScene.Error.Format}}u, SC_ERR_ENTITYLIMIT = {{(uint)SpineScene.Error.EntityLimit}}u;
            static const uint SC_ERR_PARENTDEAD = {{(uint)SpineScene.Error.ParentDead}}u, SC_ERR_TOOBIG = {{(uint)SpineScene.Error.TooBig}}u;
            static const uint SC_ERR_EMPTY = {{(uint)SpineScene.Error.Empty}}u, SC_ERR_BUSY = {{(uint)SpineScene.Error.Busy}}u;
            static const uint SC_ERR_BADCHUNK = {{(uint)SpineScene.Error.BadChunk}}u, SC_ERR_BADOFFSET = {{(uint)SpineScene.Error.BadOffset}}u;
            static const uint SC_FMT_NOTASCENE = {{(uint)SpineScene.FormatError.NotAScene}}u, SC_FMT_VERSION = {{(uint)SpineScene.FormatError.Version}}u;
            static const uint SC_FMT_TOTALWORDS = {{(uint)SpineScene.FormatError.TotalWords}}u, SC_FMT_HEADER = {{(uint)SpineScene.FormatError.Header}}u;
            static const uint SC_FMT_OFFSETS = {{(uint)SpineScene.FormatError.Offsets}}u, SC_FMT_RECORD = {{(uint)SpineScene.FormatError.Record}}u;
            static const uint SC_FMT_LOCALID = {{(uint)SpineScene.FormatError.LocalId}}u, SC_FMT_LINK = {{(uint)SpineScene.FormatError.Link}}u;
            static const uint SC_FMT_BOUNDS = {{(uint)SpineScene.FormatError.Bounds}}u, SC_FMT_FIELDWORDS = {{(uint)SpineScene.FormatError.FieldWords}}u;
            static const uint SC_FMT_EXTRA = {{(uint)SpineScene.FormatError.ExtraWords}}u;
            static const uint SC_FILE_MAGIC = 0x{{SpineScene.FileMagic:X8}}u, SC_FILE_VERSION = {{SpineScene.FileVersion}}u;
            static const uint SC_FILE_HEADER_WORDS = {{SpineScene.FileHeaderWords}}u, SC_MAX_FILE_WORDS = {{SpineScene.MaxFileWords}}u;
            static const uint SC_REQUEST_MOST = {{SpineScene.RequestMost}}u, SC_REQUEST_WORDS = {{SpineScene.RequestWords}}u;
            static const uint SC_CHUNK_WORDS = {{SpineScene.ChunkWords}}u;

            void _spineSceneClearState()
            {
                uint* st = _spineSceneScratch();
                for (uint i = 0u; i < SC_SCRATCH_BASE; i++) st[i] = 0u;
            }
            void _spineSceneResult(uint* o, uint num, uint status, uint scene, uint a, uint b, uint c, uint d, uint e)
            {
                o[0] = num; o[1] = status; o[2] = scene; o[3] = a; o[4] = b; o[5] = c; o[6] = d; o[7] = e;
            }
            void _spineSceneError(uint* o, uint num, uint scene, uint code, uint a, uint b, uint c, uint d)
            {
                _spineSceneResult(o, num, SC_STATUS_ERROR, scene, code, a, b, c, d);
            }
            void _spineSceneNeedScratch(uint* o, uint num, uint scene, uint words)
            {
                _spineSceneResult(o, num, SC_STATUS_SCRATCH, scene, words, 0u, 0u, 0u, 0u);
            }

            /// The word after a scene string at `at`, or `end + 1` when it doesn't fit within `[at, end)`.
            uint _spineSceneNextIn(uint* p, uint at, uint end)
            {
                if (at >= end) return end + 1u;
                uint len = p[at];
                if (len > (end - at - 1u) * 4u) return end + 1u;
                uint w = (len + 3u) / 4u;
                return at + 1u + w <= end ? at + 1u + w : end + 1u;
            }
            /// The word after a validated scene string at `at`.
            uint _spineSceneNextName(uint* p, uint at) { return at + 1u + (p[at] + 3u) / 4u; }
            void _spineScenePutWord(uint w, uint lo, uint hi, uint* o, uint value)
            {
                if (w >= lo && w < hi) o[w - lo] = value;
            }
            /// The local id (1..n) of `targetId` among the sorted ids of a save; 0 when outside it.
            uint _spineSceneLocalIn(uint* ids, uint n, uint targetId)
            {
                if (targetId >= SPINE_ENTITIES) return 0u;
                uint a = 0u, b = n;
                while (a < b)
                {
                    uint mid = (a + b) >> 1u;
                    if (ids[mid] < targetId) a = mid + 1u; else b = mid;
                }
                if (a < n && ids[a] == targetId) return a + 1u;
                return 0u;
            }
            Entity _spineSceneResolve(uint* map, uint count, uint local)
            {
                if (local == 0u || local > count) return ENTITY_NONE;
                return entityOf(map[local - 1u]);
            }
            /// The entity index whose record contains file word `pos` (offsets are `off[0..n]`; pos < off[n]).
            uint _spineSceneFindEntity(uint* off, uint n, uint pos)
            {
                uint lo = 0u, hi = n - 1u;
                while (lo < hi)
                {
                    uint mid = (lo + hi + 1u) >> 1u;
                    if (off[mid] <= pos) lo = mid; else hi = mid - 1u;
                }
                return lo;
            }
            """);
        for (int i = 0; i < code.Strings.Count; i++)
            EmitMatch(sb, i, SpineSceneCode.EncodeString(code.Strings[i]));
        SpineSceneSave.Emit(sb, code);
        SpineSceneLoad.Emit(sb, code);
        EmitStep(sb);
        return sb.ToString();
    }

    /// <summary>The gameplay ask helpers (sceneSave/sceneLoad/sceneInstance): emitted in unit 0 so any unit can ask without moving to the plan's batch.</summary>
    public static string RequestHelpers(SpineSlots slots) => slots.Scene is null ? "" : $$"""
        void _spineSceneRequest(uint op, uint file, uint scene, uint parent)
        {
            uint num;
            InterlockedAdd(_spineList_xanaduScene__requests()[0], 1u, num);
            num += 1u;
            uint* ob = _spineOutbox_spineSceneRequest();
            uint at = (num % {{SpineScene.RequestMost}}u) * {{SpineScene.RequestWords}}u;
            ob[at] = num; ob[at + 1u] = op; ob[at + 2u] = file; ob[at + 3u] = scene; ob[at + 4u] = parent; ob[at + 5u] = frameIndex;
        }
        void _spineSceneRequestSave(uint file, uint scene) { _spineSceneRequest({{SpineScene.OpSave}}u, file, scene, 0u); }
        void _spineSceneRequestLoad(uint file, uint scene) { _spineSceneRequest({{SpineScene.OpLoad}}u, file, scene, 0u); }
        void _spineSceneRequestInstance(uint file, uint scene, uint parent) { _spineSceneRequest({{SpineScene.OpInstance}}u, file, scene, parent); }

        """;

    private static void EmitStep(StringBuilder sb)
    {
        sb.AppendLine($$"""
            void _spineSceneStep(uint t)
            {
                uint* st = _spineSceneScratch();
                uint* inbox = _spineInbox_{{SpineScene.Inbox}}();
                uint nin = _spineCount_{{SpineScene.Inbox}}();
                uint* ob = _spineOutbox_{{SpineScene.Outbox}}();
                if (nin >= 2u)
                {
                    uint num = inbox[0], op = inbox[1];
                    if (op == SC_OP_RESET)
                    {
                        if (t == 0u) st[SC_ST_PHASE] = 0u;
                        DeviceMemoryBarrierWithGroupSync();
                        return;
                    }
                    if (op == SC_OP_SAVE)
                    {
                        if (nin < 5u)
                        {
                            if (t == 0u) _spineSceneError(ob, num, 0u, SC_ERR_FORMAT, SC_FMT_HEADER, 0u, 0u, 0u);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        if (st[SC_ST_PHASE] != 0u && st[SC_ST_PHASE] != SC_PHASE_SAVE)
                        {
                            if (t == 0u) _spineSceneError(ob, num, inbox[2], SC_ERR_BUSY, 0u, 0u, 0u, 0u);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        _spineSceneSaveStart(t, num, inbox[2], inbox[4]);
                        DeviceMemoryBarrierWithGroupSync();
                        if (st[SC_ST_PHASE] == SC_PHASE_SAVE)
                        {
                            _spineSceneSaveEmit(t);
                            DeviceMemoryBarrierWithGroupSync();
                        }
                        return;
                    }
                    if (op == SC_OP_SAVESEEK)
                    {
                        uint offset = nin >= 3u ? inbox[2] : 0xFFFFFFFFu;
                        if (nin < 3u || st[SC_ST_PHASE] != SC_PHASE_SAVE || st[SC_ST_SAVE_NUM] != num || offset >= st[SC_ST_SAVE_TOTAL])
                        {
                            if (t == 0u)
                                _spineSceneError(ob, num, st[SC_ST_SAVE_SCENE], SC_ERR_BADOFFSET, offset, st[SC_ST_SAVE_TOTAL], 0u, 0u);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        if (t == 0u) st[SC_ST_SAVE_CURSOR] = offset;
                        DeviceMemoryBarrierWithGroupSync();
                        _spineSceneSaveEmit(t);
                        DeviceMemoryBarrierWithGroupSync();
                        return;
                    }
                    if (op == SC_OP_LOAD || op == SC_OP_INSTANCE)
                    {
                        uint scene = inbox[2];
                        if (st[SC_ST_PHASE] != 0u)
                        {
                            if (t == 0u) _spineSceneError(ob, num, scene, SC_ERR_BUSY, 0u, 0u, 0u, 0u);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        if (nin < 8u)
                        {
                            if (t == 0u) _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_HEADER, 0u, 0u, 0u);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        uint parent = inbox[3], total = inbox[4], cap = inbox[5], off = inbox[6], words = inbox[7];
                        bool bad = off != 0u || words > nin - 8u || total > SC_MAX_FILE_WORDS;
                        if (bad)
                        {
                            if (t == 0u) _spineSceneError(ob, num, scene, SC_ERR_BADCHUNK, 0u, off, 0u, 0u);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        if (total == 0u)
                        {
                            if (t == 0u) _spineSceneError(ob, num, scene, SC_ERR_EMPTY, 0u, 0u, 0u, 0u);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        uint want = SC_SCRATCH_BASE + total + total / 4u + 16u;
                        if (cap < want)
                        {
                            if (t == 0u) _spineSceneNeedScratch(ob, num, scene, want);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        if (t == 0u)
                        {
                            st[SC_ST_PHASE] = SC_PHASE_RECEIVE; st[SC_ST_NUM] = num; st[SC_ST_OP] = op; st[SC_ST_SCENE] = scene;
                            st[SC_ST_PARENT] = parent; st[SC_ST_TOTAL] = total; st[SC_ST_CAP] = cap; st[SC_ST_RECEIVED] = words;
                            st[SC_ST_EC] = 0u; st[SC_ST_FILESCENE] = 0u; st[SC_ST_EFFECTIVE] = scene;
                            st[SC_ST_SPAWN] = 0u; st[SC_ST_APPLY] = 0u; st[SC_ST_ERR] = 0xFFFFFFFFu; st[SC_ST_MAP] = 0u;
                        }
                        DeviceMemoryBarrierWithGroupSync();
                        uint* data = st + SC_SCRATCH_BASE;
                        for (uint k = t; k < words; k += SC_THREADS) data[k] = inbox[8u + k];
                        DeviceMemoryBarrierWithGroupSync();
                    }
                    else if (op == SC_OP_CHUNK)
                    {
                        if (nin < 4u)
                        {
                            if (t == 0u) _spineSceneError(ob, num, 0u, SC_ERR_BADCHUNK, 0u, 0u, 0u, 0u);
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        uint off = inbox[2], words = inbox[3];
                        bool bad = st[SC_ST_PHASE] != SC_PHASE_RECEIVE || st[SC_ST_NUM] != num || off != st[SC_ST_RECEIVED]
                            || words > nin - 4u || st[SC_ST_RECEIVED] + words > st[SC_ST_TOTAL];
                        if (bad)
                        {
                            if (t == 0u)
                            {
                                _spineSceneError(ob, num, st[SC_ST_SCENE], SC_ERR_BADCHUNK, st[SC_ST_RECEIVED], off, 0u, 0u);
                                if (st[SC_ST_PHASE] == SC_PHASE_RECEIVE) st[SC_ST_PHASE] = 0u;
                            }
                            DeviceMemoryBarrierWithGroupSync();
                            return;
                        }
                        uint* data = st + SC_SCRATCH_BASE;
                        for (uint k = t; k < words; k += SC_THREADS) data[off + k] = inbox[4u + k];
                        if (t == 0u) st[SC_ST_RECEIVED] = off + words;
                        DeviceMemoryBarrierWithGroupSync();
                    }
                    else
                    {
                        if (t == 0u) _spineSceneError(ob, num, 0u, SC_ERR_BADCHUNK, op, 0u, 0u, 0u);
                        DeviceMemoryBarrierWithGroupSync();
                        return;
                    }
                }
                uint phase = st[SC_ST_PHASE];
                if (phase == SC_PHASE_SAVE)
                {
                    _spineSceneSaveEmit(t);
                    DeviceMemoryBarrierWithGroupSync();
                    return;
                }
                if (phase == SC_PHASE_RECEIVE)
                {
                    if (st[SC_ST_RECEIVED] < st[SC_ST_TOTAL]) return;
                    _spineSceneValidate(t);
                    DeviceMemoryBarrierWithGroupSync();
                    phase = st[SC_ST_PHASE];
                    if (phase == 0u) return;
                }
                if (phase == SC_PHASE_SPAWN)
                {
                    _spineSceneSpawnBatch(t);
                    DeviceMemoryBarrierWithGroupSync();
                    phase = st[SC_ST_PHASE];
                }
                if (phase == SC_PHASE_APPLY)
                {
                    _spineSceneApplyBatch(t);
                    DeviceMemoryBarrierWithGroupSync();
                }
            }
            """);
    }

    private static void EmitMatch(StringBuilder sb, int id, List<uint> words)
    {
        sb.AppendLine($"bool _spineSceneIs_{id}(uint* p, uint at)");
        sb.AppendLine("{");
        sb.AppendLine($"    if (p[at] != {words[0]}u) return false;");
        for (int k = 1; k < words.Count; k++)
            sb.AppendLine($"    if (p[at + {k}u] != 0x{words[k]:X8}u) return false;");
        sb.AppendLine("    return true;");
        sb.AppendLine("}");
    }
}
