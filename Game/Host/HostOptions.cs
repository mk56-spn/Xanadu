using System.IO;

namespace Xanadu.Host;

/// <summary>Command-line options for the host.</summary>
/// <param name="ShotPath">Where <c>--shot=&lt;path&gt;</c> saves a PNG of the frame before quitting; null to run normally.</param>
/// <param name="ShotFrame">Which frame the shot is taken on, so the game has settled (<c>--shot-frame=&lt;n&gt;</c>).</param>
/// <param name="Play">
/// <c>--play</c> starts the first playable level, <c>--play=&lt;name&gt;</c> the first whose name or file name contains it;
/// null starts on the profiles screen like the Godot build.
/// </param>
/// <param name="Editor"><c>--editor</c> starts in the editor; with <c>--play</c>, on that level.</param>
/// <param name="Demo"><c>--demo</c> plays a level made in memory (<see cref="DemoLevel"/>).</param>
/// <param name="Auto"><c>--auto</c> plays every note perfectly by itself (<c>AutoPlaySystem</c>).</param>
/// <param name="Replay"><c>--replay=&lt;name&gt;</c> watches the newest saved replay whose file name contains it.</param>
/// <param name="Scene"><c>--scene=&lt;name&gt;</c> starts on that screen (a <c>SceneKind</c> name, any case), for checking one screen.</param>
/// <param name="Stack"><c>--stack=&lt;module&gt;</c> runs that Spine stack over the whole frame (<see cref="HostStack"/>), e.g. <c>launcher/launcher</c>.</param>
/// <param name="Tape"><c>--tape=&lt;name&gt;</c> with <c>--stack</c>: the stack runs on that input tape (<see cref="InputTape"/>), then on yours.</param>
internal sealed record HostOptions(string? ShotPath, int ShotFrame, uint WindowWidth, uint WindowHeight, string? Play, bool Editor, bool Demo, string? Scene, bool Auto = false, string? Replay = null, string? Stack = null, string? Tape = null)
{
    public static HostOptions Parse(string[] args)
    {
        string? shot = null;
        string? play = null;
        string? scene = null, replay = null, stack = null, tape = null;
        bool editor = false, demo = false, auto = false;
        int frame = 60;
        uint width = 1280, height = 720;
        foreach (string arg in args)
        {
            if (arg.StartsWith("--shot=", StringComparison.Ordinal))
                shot = Path.GetFullPath(arg["--shot=".Length..]);
            else if (arg.StartsWith("--shot-frame=", StringComparison.Ordinal))
                frame = int.Parse(arg["--shot-frame=".Length..]);
            else if (arg.StartsWith("--resolution=", StringComparison.Ordinal))
            {
                string[] size = arg["--resolution=".Length..].Split('x');
                width = uint.Parse(size[0]);
                height = uint.Parse(size[1]);
            }
            else if (arg == "--play")
                play = "";
            else if (arg.StartsWith("--play=", StringComparison.Ordinal))
                play = arg["--play=".Length..];
            else if (arg == "--editor")
                editor = true;
            else if (arg == "--demo")
                demo = true;
            else if (arg == "--auto")
                auto = true;
            else if (arg.StartsWith("--replay=", StringComparison.Ordinal))
                replay = arg["--replay=".Length..];
            else if (arg.StartsWith("--scene=", StringComparison.Ordinal))
                scene = arg["--scene=".Length..];
            else if (arg.StartsWith("--stack=", StringComparison.Ordinal))
                stack = arg["--stack=".Length..];
            else if (arg.StartsWith("--tape=", StringComparison.Ordinal))
                tape = arg["--tape=".Length..];
            else
                throw new ArgumentException($"Unknown argument: {arg}");
        }

        return new HostOptions(shot, frame, width, height, play, editor, demo, scene, auto, replay, stack, tape);
    }
}
