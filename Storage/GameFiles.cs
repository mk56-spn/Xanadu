using Xanadu.Core.Particles;
using Xanadu.Core.Storage;
using Xanadu.Model.Levels;
using Xanadu.Serialisation.Osu;
using Xanadu.Serialisation.Simfiles;
using Xanadu.Slang;
using Xanadu.Storage.Levels;
using Xanadu.Storage.Osu;
using Xanadu.Storage.Particles;
using Xanadu.Storage.Scenes;
using Xanadu.Storage.Shaders;
using Xanadu.Storage.Simfiles;

namespace Xanadu.Storage;

/// <summary>
/// Hooks the game's files into the lower layers that only declare what they
/// need: the particle library's file (Core) and the list of shader stacks
/// (Model), the shader folders the IDE edits and the shader data files buffer pools load and save (Slang). Every app calls <see cref="Install"/> once, before it builds anything.
/// </summary>
public static class GameFiles
{
    public static void Install()
    {
        ParticleLibrary.Use(new ParticleLibraryFile());
        ShaderStacks.Use(new ShaderStackStore());
        CodeTemplates.Use(new CodeTemplateFile());
        ShaderData.Use(new ShaderDataStore());
        Xanadu.Slang.Scenes.Use(new SceneStore(), new SceneStore("user://saves"));
        WorldBackups.Use(new Xanadu.Storage.Spine.WorldBackupStore());
        SimSongs.Use(new SimfileStore());
        OsuMaps.Use(new OsuMapStore());
        // A shader names a song of the game's library by its key (SongKeys); the catalog and audio stay here.
        SongStore? songs = null;
        SongKeys.Resolve = (lo, hi) =>
        {
            songs ??= new SongStore(catalogPath: GamePaths.Full(SongStore.CatalogFile));
            foreach (SongDocument song in songs.LoadAll())
                if (SongKeys.Of(song.Slug) == (lo, hi) || SongKeys.Of(song.Id) == (lo, hi))
                    return songs.Open(song.Id)?.AudioFile;
            return null;
        };
    }
}
