using System;
using System.IO;
using System.Threading.Tasks;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Host;

/// <summary>Reads, checks and writes scene files and saved games through Storage, on another thread than the frame's.</summary>
internal static class SceneFileWork
{
    public static Task<SceneFileRead> Read(ISceneStore? store, string name, SpineSavedLayout saved, bool cell = false) => Task.Run(() =>
    {
        if (store is null)
            return Bad(SceneProblem.Disk, "no scene store is installed");
        try
        {
            if (store.Read(name) is not { } bytes)
                return Bad(SceneProblem.Missing, "no such scene file");
            // The scene step checks every record before it makes anything of a file, so a cell, one of many while the game goes on, isn't
            // read here too: its objects would keep the garbage collector busy, which holds frames up.
            if (cell)
                return bytes.Length % 4 == 0 && bytes.Length > 0 ? new SceneFileRead(bytes, 0u, 0u, []) : Bad(SceneProblem.Broken, "its bytes aren't whole words");
            SceneDocument document = SceneBinary.Read(bytes);
            return new SceneFileRead(bytes, document.SceneId, document.GameVersion, SceneWarnings.Of(document, saved));
        }
        catch (SceneFormatException error)
        {
            return Bad(SceneProblem.Broken, error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Bad(SceneProblem.Disk, error.Message);
        }
    });

    /// <summary>Writes what the GPU saved, with the version its game gave it; null, or why it wasn't written.</summary>
    public static Task<string?> Write(ISceneStore? store, string name, uint[] words, uint version) => Task.Run(() =>
    {
        if (store is null)
            return "no scene store is installed";
        words[SceneBinary.GameVersionAt] = version;
        try
        {
            _ = SceneBinary.ReadWords(words);
            return store.Write(name, SceneBinary.ToBytes(words));
        }
        catch (SceneFormatException error)
        {
            return $"the GPU wrote an invalid scene ({error.Message})";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return error.Message;
        }
    });

    public static Task<string?> Delete(ISceneStore? store, string name) =>
        Task.Run(() => store is null ? "no scene store is installed" : store.Delete(name));

    /// <summary>What a game's slots hold, for its menu of saved games.</summary>
    public static Task<SceneSlot[]> Slots(ISceneStore? store, string folder, SpineSavedLayout saved) => Task.Run(() =>
    {
        var slots = new SceneSlot[SpineScene.Slots];
        for (uint i = 0; store is not null && i < slots.Length; i++)
        {
            string name = SlotName(folder, i);
            if (store.Written(name) is not { } written)
                continue;
            SceneFileRead read = Read(store, name, saved).Result;
            uint minutes = (uint)Math.Clamp((DateTime.UtcNow - written).TotalMinutes, 0, uint.MaxValue);
            slots[i] = new SceneSlot(read.Problem == SceneProblem.None ? 1u : 2u, read.Version, minutes, 0u);
        }
        return slots;
    });

    public static string SlotName(string folder, uint slot) => slot == SpineScene.SettingsSlot ? $"{folder}/settings" : $"{folder}/slot{slot}";

    private static SceneFileRead Bad(SceneProblem problem, string why) => new([], 0u, 0u, [], problem, why);
}
