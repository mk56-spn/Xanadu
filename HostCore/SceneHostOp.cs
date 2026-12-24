using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Xanadu.Slang.Spine;

namespace Xanadu.Host;

/// <summary>
/// One scene operation the host session queues or runs (<see cref="SpineScene"/>'s operations). Files are read and written off the
/// frame, so a load or save never holds one up.
/// </summary>
internal sealed class SceneHostOp
{
    public required uint Code;
    /// <summary>The file as the game named it, a declared scene's index or a saved game's slot, and its name on the disk.</summary>
    public uint FileIndex;
    public string Name = "";
    public uint Number, SceneId, ParentId, Version;
    /// <summary>The file being read, once nothing queued before this may still write it.</summary>
    public Task<SceneFileRead>? Reading;
    /// <summary>The disk's answer to a save or a deletion: null, or why it refused.</summary>
    public Task<string?>? Writing;
    /// <summary>The scene is the file's own (the host's own load), not one the ask named.</summary>
    public bool OwnScene;

    public bool Slot => (FileIndex & SpineScene.SlotBit) != 0;
    /// <summary>A map's cell: one without a file is an empty part of the map.</summary>
    public bool Cell => !Slot && (FileIndex & SpineScene.CellBit) != 0;
    /// <summary>A file that needn't be there: a map's cell, and the settings of who has changed none.</summary>
    public bool Optional => Cell || FileIndex == (SpineScene.SettingsSlot | SpineScene.SlotBit);
    public bool Save => Code == SpineScene.OpSave;
    public bool Loads => Code is SpineScene.OpLoad or SpineScene.OpInstance;
    public ReadOnlySpan<uint> Words => Reading is { IsCompletedSuccessfully: true } read ? MemoryMarshal.Cast<byte, uint>(read.Result.File) : [];

    /// <summary>What a notice calls it.</summary>
    public string Shown => Slot ? $"saved game {Name}" : Name.Length == 0 ? $"scene {SceneId}" : $"scene {Name}.xscene";

    /// <summary>Finds what the file the game named is called on the disk; null, or why there is none.</summary>
    public string? Find(SpinePlan plan, string saves)
    {
        if (Slot)
        {
            uint slot = FileIndex & ~SpineScene.SlotBit;
            Name = SceneFileWork.SlotName(saves, slot);
            return slot <= SpineScene.SettingsSlot ? null : $"there is no slot {slot} (a game has {SpineScene.Slots})";
        }
        (uint file, (int Column, int Row)? cell) = SpineScene.FileOf(FileIndex);
        if (file >= (uint)plan.SceneFiles.Count)
            return $"file #{file} isn't declared with scene Name = \"path\";";
        Name = plan.SceneFiles[(int)file] + (cell is var (column, row) ? $"/{column}_{row}" : "");
        return null;
    }
}

/// <summary>A scene file as read: its bytes, whose scene it is, the version its game gave it, what it holds that the plan doesn't, or what was wrong.</summary>
internal sealed record SceneFileRead(byte[] File, uint SceneId, uint Version, List<string> Warnings, SceneProblem Problem = SceneProblem.None, string Why = "");
