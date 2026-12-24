namespace Xanadu.Slang.Spine;

/// <summary>
/// A frame's CPU→GPU buffer writes, scattered by one dispatch from the transfer buffer the CPU mapped them into, read in
/// place through its address. A copy pass did it before, one copy a write, and SDL fences every copy on its own. The CPU
/// cuts each write into chunks of at most <see cref="ChunkWords"/> words and lists them after its bytes, a workgroup a
/// chunk: a head { chunks, groups along x } an entry long, then each chunk's { to, from (addresses), words, whether it is
/// a frame's own }. A world that is held takes nothing of a frame's own: that frame is recorded again (SpineKeptFrames). A list
/// longer than a dispatch's 65535 groups along x goes on in rows.
/// </summary>
public static class SpineUploadCodegen
{
    public const string Entry = "_spine_upload";

    /// <summary>The words one workgroup copies, a thread each.</summary>
    public const int ChunkWords = 256;

    /// <summary>A chunk's entry in the list, in words.</summary>
    public const int ChunkEntryWords = 8;

    /// <summary>The groups along x of a list of <paramref name="chunks"/>, and the rows.</summary>
    public static (uint X, uint Y) Groups(uint chunks) => chunks <= 65535u ? (chunks, 1u) : (65535u, (chunks + 65534u) / 65535u);

    /// <summary>The chunk list's address is the frame's <c>upload</c>.</summary>
    public static string Source() => $$"""
        [shader("compute")] [numthreads({{ChunkWords}}, 1, 1)]
        void {{Entry}}(uint3 _gid : SV_GroupThreadID, uint3 _wg : SV_GroupID)
        {
            uint* list = (uint*)(uint64_t(_spineFrame.upload.x) | (uint64_t(_spineFrame.upload.y) << 32));
            uint at = _wg.y * list[1] + _wg.x;
            if (at >= list[0]) return;
            uint* chunk = list + (at + 1u) * {{ChunkEntryWords}}u;
            if (_gid.x >= chunk[4] || (chunk[5] != 0u && _spineHeld())) return;
            uint* to = (uint*)(uint64_t(chunk[0]) | (uint64_t(chunk[1]) << 32));
            uint* from = (uint*)(uint64_t(chunk[2]) | (uint64_t(chunk[3]) << 32));
            to[_gid.x] = from[_gid.x];
        }
        """;
}
