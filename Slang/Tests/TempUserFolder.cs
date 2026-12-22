using System;
using System.IO;
using Xanadu.Core.Storage;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The game's user folder moved to a temporary one, until disposed. The folders are the whole process's, so make it only
/// inside a <see cref="GpuSpine"/> job: those run one at a time, and no other test reads the folders.
/// </summary>
internal sealed class TempUserFolder : IDisposable
{
    private readonly string _game = GamePaths.GameFolder;
    private readonly string _user = GamePaths.UserFolder("xanadu");
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "xanadu-user-test-" + Guid.NewGuid().ToString("N"));

    public TempUserFolder() => GamePaths.UseRoots(_game, _temp);

    public void Dispose()
    {
        GamePaths.UseRoots(_game, _user);
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
    }
}
