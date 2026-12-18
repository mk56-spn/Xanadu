using System;
using System.IO;
using Xanadu.Host;
using Xanadu.Tools.LevelEditor;

// dotnet run --project Tools/LevelEditor                   -> the empty GPU level editor
// dotnet run --project Tools/LevelEditor -- --play         -> starts straight in gameplay_v5 play mode
// dotnet run --project Tools/LevelEditor -- --stack=<path> -> runs that Spine stack (Spine/learn/scene, game/gameplay_v6) on PLAY and starts playing it
// dotnet run --project Tools/LevelEditor -- --shot=<png>   -> saves frame 60 and quits (--shot-frame=<n> to pick)
// dotnet run --project Tools/LevelEditor -- --resolution=WxH -> window size (default 1600x900)
string? shot = null;
string? stack = null;
int frame = 60;
uint width = 1600, height = 900;
bool startPlaying = false;

foreach (string arg in args)
{
    if (arg.StartsWith("--shot=", StringComparison.Ordinal))
        shot = Path.GetFullPath(arg["--shot=".Length..]);
    else if (arg.StartsWith("--shot-frame=", StringComparison.Ordinal))
        frame = int.Parse(arg["--shot-frame=".Length..]);
    else if (arg == "--play")
        startPlaying = true;
    else if (arg.StartsWith("--stack=", StringComparison.Ordinal))
    {
        stack = arg["--stack=".Length..];
        startPlaying = true;
    }
    else if (arg.StartsWith("--resolution=", StringComparison.Ordinal))
    {
        string[] size = arg["--resolution=".Length..].Split('x');
        width = uint.Parse(size[0]);
        height = uint.Parse(size[1]);
    }
    else
        throw new ArgumentException($"Unknown argument: {arg}");
}

new LevelEditorApp(new HostWindowOptions(width, height, shot, frame), startPlaying, stack).Run();
