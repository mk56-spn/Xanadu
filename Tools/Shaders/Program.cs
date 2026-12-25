using System.IO;
using System.Linq;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Tools.Shaders;

// dotnet run --project Tools/Shaders                        -> the shader tool, on the first shipped effect
// dotnet run --project Tools/Shaders -- --open=<name>       -> opens that one first (Game/note_background, its path, or just its last part: marathon)
// dotnet run --project Tools/Shaders -- --project=<name>    -> opens that project without asking (game, learn, misc, …, canvas)
// dotnet run --project Tools/Shaders -- --song[=<name>]     -> plays a song from the game's catalog on a loop, the previews on its time and beats
// dotnet run --project Tools/Shaders -- --graph            -> starts with the render graph where the code is (GRAPH on)
// dotnet run --project Tools/Shaders -- --fill             -> the preview over the whole window (a full-size shot)
// dotnet run --project Tools/Shaders -- --expand[=N]      -> starts with the preview expanded, or expands it on host frame N (its corner button brings the editor back)
// dotnet run --project Tools/Shaders -- --triangles        -> starts with the TRIANGLES overlay on
// dotnet run --project Tools/Shaders -- --picker           -> starts with the SHADERS grid open, on the open stack's tab
// dotnet run --project Tools/Shaders -- --docs[=<page>]    -> starts with the built-in docs down, on that page (` toggles them)
// dotnet run --project Tools/Shaders -- --check-manual     -> compiles every example in the Manual and checks the errors it quotes, then quits
// dotnet run --project Tools/Shaders -- --bake=<folder>    -> compiles its own shaders and font tables into that folder, then quits: the build's last step
// dotnet run --project Tools/Shaders -- --split            -> starts with two views of the code side by side
// dotnet run --project Tools/Shaders -- --add-file         -> starts with "+ FILE"'s list of kinds of file up (a stack only)
// dotnet run --project Tools/Shaders -- --shot=<png>        -> saves frame 60 and quits (--shot-frame=<n> to pick)
// dotnet run --project Tools/Shaders -- --resolution=WxH    -> window size (default 1600x900)
// dotnet run --project Tools/Shaders -- --beside=<name>     -> another stack drawn after the open one, over the same quad (two materials)
// dotnet run --project Tools/Shaders -- --under=<name>      -> another stack drawn before the open one, over the same quad (what it reads under it)
// dotnet run --project Tools/Shaders -- --text=<line>       -> the open stack draws that line (a quad per glyph) instead of its quad
// dotnet run --project Tools/Shaders -- --post=<name>       -> a stack on the renderer's post list, drawn over the whole window last
// dotnet run --project Tools/Shaders -- --resources[=<name>] -> the RESOURCES panel open, that pass or resource inspected
// dotnet run --project Tools/Shaders -- --tape=<name>         -> the first Spine stack shown replays user://spine-tapes/<name>.tape
// dotnet run --project Tools/Shaders -- --fixture=<name>|none -> a hosted stack runs from that fixture (default: its first)
// dotnet run --project Tools/Shaders -- --then=<list>      -> once paused, those commands in turn: step:N, back, run, open:<name>, … (clicks and keys: Tools/UiMcp)
// dotnet run --project Tools/Shaders -- --run-to=<pass>[:N] -> once paused, the frame stopped after that pass, then N nodes on
// dotnet run --project Tools/Shaders -- --spirv            -> opens the stack's SPIR-V tab after its first good compile
// dotnet run --project Tools/Shaders -- --caret=<line>:<col> -> the caret starts there (from 0), showing that shape's handles
// dotnet run --project Tools/Shaders -- --zoom=Z[,x,y]     -> the preview starts zoomed Z times about its middle, panned x, y stage pixels
// dotnet run --project Tools/Shaders -- --find=<text>[ --replace=<text>] -> starts with the find bar open on that text
// dotnet run --project Tools/Shaders -- --find=<text> --carets -> starts with every match of that text selected, a caret at each
// dotnet run --project Tools/Shaders -- --search=<kind>[:<query>] -> starts with a search up: files, names, text, line, actions, everything
// dotnet run --project Tools/Shaders -- --code-zoom=N      -> the code starts N steps up the type scale (negative: down), as Ctrl+Alt+= does
// dotnet run --project Tools/Shaders -- --template=<name>   -> types that template's name on a new line after the caret's and expands it (Tab), its first field selected
// dotnet run --project Tools/Shaders -- --type=<text>       -> types that text at the caret, a letter at a time (with --caret); \t takes the completion list's choice
// dotnet run --project Tools/Shaders -- --history=N         -> shows the open file's Nth newest copy from local history beside it, the changes marked
// dotnet run --project Tools/Shaders -- --inspect=x,y       -> starts with the pixel inspector on, at that pixel of the canvas
// dotnet run --project Tools/Shaders -- --undefined        -> starts with the undefined-behaviour map on (UB)
// dotnet run --project Tools/Shaders -- --size=1080|540|270 -> the preview renders at that size, scaled into the viewport
// dotnet run --project Tools/Shaders -- --values           -> starts with the value map on, of the caret's line (VALUE; with --caret)
// dotnet run --project Tools/Shaders -- --cost             -> starts with the per-pixel cost map on (COST)
// dotnet run --project Tools/Shaders -- --compare[=swap]    -> starts comparing with the saved stack (saved left; swap: right)
// dotnet run --project Tools/Shaders -- --edit=<from>=><to> -> opens the first stack with that text replaced in its files (unsaved edits)
// dotnet run --project Tools/Shaders -- --preview-shot[-large]=<png>[@N] -> on the tool's frame N (default 40) saves the preview alone there
string? shot = null, open = null;
bool graph = false;
int frame = 60;
uint width = 1600, height = 900;
Xanadu.Storage.GameFiles.Install();
if (args is ["--check-manual"])
{
    Environment.Exit(ManualCheck.Run() == 0 ? 0 : 1);
}
if (args is [var only] && only.StartsWith("--bake=", StringComparison.Ordinal))
{
    ShaderBake.Run(only["--bake=".Length..]);
    return;
}
foreach (string arg in args)
{
    if (arg.StartsWith("--shot=", StringComparison.Ordinal))
        shot = Path.GetFullPath(arg["--shot=".Length..]);
    else if (arg.StartsWith("--shot-frame=", StringComparison.Ordinal))
        frame = int.Parse(arg["--shot-frame=".Length..]);
    else if (arg.StartsWith("--open=", StringComparison.Ordinal))
        open = arg["--open=".Length..];
    else if (arg.StartsWith("--beside=", StringComparison.Ordinal))
        EffectPreview.Beside = arg["--beside=".Length..];
    else if (arg.StartsWith("--under=", StringComparison.Ordinal))
        EffectPreview.Under = arg["--under=".Length..];
    else if (arg.StartsWith("--text=", StringComparison.Ordinal))
        EffectPreview.Text = arg["--text=".Length..];
    else if (arg.StartsWith("--post=", StringComparison.Ordinal))
        EffectPreview.Post = arg["--post=".Length..];
    else if (arg.StartsWith("--caret=", StringComparison.Ordinal))
    {
        string[] place = arg["--caret=".Length..].Split(':');
        Xanadu.Host.Tools.ShaderEditing.PreviewHandles.StartCaret = (int.Parse(place[0]), int.Parse(place[1]));
    }
    else if (arg.StartsWith("--zoom=", StringComparison.Ordinal))
    {
        float[] view = [.. arg["--zoom=".Length..].Split(',').Select(n => float.Parse(n, System.Globalization.CultureInfo.InvariantCulture))];
        PreviewView.Start = new Xanadu.Ui.Ecs.Ui.PanZoom { Zoom = view[0], Pan = view.Length > 2 ? new(view[1], view[2]) : default };
    }
    else if (arg.StartsWith("--song", StringComparison.Ordinal))
        Xanadu.Tools.Shaders.SongPlayback.Pick = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : "";
    else if (arg.StartsWith("--project=", StringComparison.Ordinal))
        Xanadu.Tools.Shaders.ProjectSystem.StartProject = arg["--project=".Length..];
    else if (arg == "--graph")
        graph = true;
    else if (arg.StartsWith("--expand", StringComparison.Ordinal))
        Xanadu.Host.Tools.ShaderEditing.PreviewExpand.ExpandAt = arg.Contains('=') ? int.Parse(arg["--expand=".Length..]) : 0;
    else if (arg == "--triangles")
        Xanadu.Tools.Shaders.ShaderToolApp.StartTriangles = true;
    else if (arg == "--picker")
        ShaderGrid.StartOpen = true;
    else if (arg == "--docs")
        ShaderDocs.StartPage = 0;
    else if (arg.StartsWith("--docs=", StringComparison.Ordinal))
        ShaderDocs.StartPage = int.Parse(arg["--docs=".Length..]);
    else if (arg.StartsWith("--resources", StringComparison.Ordinal))
    {
        Xanadu.Host.Tools.ShaderEditing.PlanPanels.StartOpen = true;
        Xanadu.Host.Tools.ShaderEditing.PlanPanels.StartPick = arg.Contains('=') ? arg[(arg.IndexOf('=') + 1)..] : null;
    }
    else if (arg.StartsWith("--watch=", StringComparison.Ordinal))
        Xanadu.Host.Tools.ShaderEditing.PlanPanels.StartWatch = arg["--watch=".Length..];
    else if (arg == "--perf")
        Xanadu.Tools.Shaders.FooterSystem.StartOpen = Xanadu.Tools.Shaders.ToolCommand.Perf;
    else if (arg == "--output")
        Xanadu.Tools.Shaders.FooterSystem.StartOpen = Xanadu.Tools.Shaders.ToolCommand.Output;
    else if (arg == "--timeline")
        Xanadu.Tools.Shaders.FooterSystem.StartOpen = Xanadu.Tools.Shaders.ToolCommand.Timeline;
    else if (arg == "--perf-pin")
        Xanadu.Host.Tools.ShaderEditing.PerfDock.StartPin = true;
    else if (arg == "--perf-whole")
        Xanadu.Host.Tools.ShaderEditing.PerfDock.StartWhole = true;
    else if (arg.StartsWith("--pause=", StringComparison.Ordinal))
        Xanadu.Tools.Shaders.RunStripSystem.PauseAt = long.Parse(arg["--pause=".Length..]);
    else if (arg.StartsWith("--run-to=", StringComparison.Ordinal))
    {
        string[] to = arg["--run-to=".Length..].Split(':');
        Xanadu.Tools.Shaders.RunStripSystem.RunToAt = (to[0], to.Length > 1 ? int.Parse(to[1]) : 0);
    }
    else if (arg.StartsWith("--seek=", StringComparison.Ordinal))
        Xanadu.Tools.Shaders.RunStripSystem.SeekTo = double.Parse(arg["--seek=".Length..], System.Globalization.CultureInfo.InvariantCulture);
    else if (arg.StartsWith("--then=", StringComparison.Ordinal))
        Xanadu.Tools.Shaders.RunStripSystem.ThenPress(arg["--then=".Length..]);
    else if (arg.StartsWith("--tape=", StringComparison.Ordinal))
        Xanadu.Host.InputTape.StartRequested = arg["--tape=".Length..];
    else if (arg.StartsWith("--fixture=", StringComparison.Ordinal))
        Xanadu.Host.Tools.ShaderEditing.StackFixtures.StartRequested = arg["--fixture=".Length..] is "none" ? "" : arg["--fixture=".Length..];
    else if (arg == "--spirv")
        ShaderCodeEditor.StartSpirv = true;
    else if (arg == "--split")
        Xanadu.Host.Tools.ShaderEditing.CodeViews.StartSplit = true;
    else if (arg == "--add-file")
        Xanadu.Host.Tools.ShaderEditing.FilePresets.StartOpen = true;
    else if (arg.StartsWith("--find=", StringComparison.Ordinal))
        Xanadu.Host.Tools.ShaderEditing.FindBar.StartQuery = arg["--find=".Length..];
    else if (arg.StartsWith("--replace=", StringComparison.Ordinal))
        Xanadu.Host.Tools.ShaderEditing.FindBar.StartReplace = arg["--replace=".Length..];
    else if (arg.StartsWith("--search=", StringComparison.Ordinal))
    {
        string[] search = arg["--search=".Length..].Split(':', 2);
        Xanadu.Tools.Shaders.ShaderSearch.Start = (search[0], search.Length > 1 ? search[1] : "");
    }
    else if (arg.StartsWith("--inspect=", StringComparison.Ordinal))
    {
        float[] at = [.. arg["--inspect=".Length..].Split(',').Select(n => float.Parse(n, System.Globalization.CultureInfo.InvariantCulture))];
        Xanadu.Host.Tools.ShaderEditing.PixelInspector.Start = new System.Numerics.Vector2(at[0], at[1]);
    }
    else if (arg.StartsWith("--code-zoom=", StringComparison.Ordinal))
        Xanadu.Ui.Ecs.Ui.TextEditors.FirstSize = Xanadu.Ui.Ecs.Ui.TextEditorView.Zoom(Xanadu.Ui.Ecs.Ui.TextEditorView.DefaultSize, int.Parse(arg["--code-zoom=".Length..]));
    else if (arg.StartsWith("--size=", StringComparison.Ordinal))
        Xanadu.Tools.Shaders.ToolbarSystem.StartSize = arg["--size=".Length..] switch
        {
            "1080" => ToolCommand.SizeFull, "540" => ToolCommand.SizeHalf, "270" => ToolCommand.SizeQuarter, _ => ToolCommand.SizeFit,
        };
    else if (arg is "--undefined" or "--values" or "--cost")
        Xanadu.Tools.Shaders.ToolbarSystem.StartMap = arg switch { "--undefined" => ToolCommand.Undefined, "--values" => ToolCommand.Values, _ => ToolCommand.Cost };
    else if (arg.StartsWith("--compare", StringComparison.Ordinal))
        Xanadu.Tools.Shaders.ToolbarSystem.StartCompare = (true, arg == "--compare=swap");
    else if (arg.StartsWith("--edit=", StringComparison.Ordinal) && arg["--edit=".Length..].Split("=>", 2) is [var editFrom, var editTo])
        Xanadu.Tools.Shaders.SessionSystem.StartEdit = (editFrom, editTo);
    else if (arg.StartsWith("--preview-shot", StringComparison.Ordinal))
    {
        string[] at = arg[(arg.IndexOf('=') + 1)..].Split('@');
        Xanadu.Tools.Shaders.ToolbarSystem.ShotAt = (at.Length > 1 ? int.Parse(at[1]) : 40, arg.StartsWith("--preview-shot-large", StringComparison.Ordinal), Path.GetFullPath(at[0]));
    }
    else if (arg.StartsWith("--template=", StringComparison.Ordinal))
        Xanadu.Host.Tools.ShaderEditing.CompletionPopup.StartTemplate = arg["--template=".Length..];
    else if (arg.StartsWith("--type=", StringComparison.Ordinal))
        Xanadu.Host.Tools.ShaderEditing.CodeAssists.StartTyped = arg["--type=".Length..].Replace("\\t", "\t");
    else if (arg.StartsWith("--history=", StringComparison.Ordinal))
        Xanadu.Tools.Shaders.ShaderSearch.StartHistory = int.Parse(arg["--history=".Length..]);
    else if (arg == "--carets")
        Xanadu.Host.Tools.ShaderEditing.FindBar.StartCarets = true;
    else if (arg.StartsWith("--assist=", StringComparison.Ordinal))
        Xanadu.Host.Tools.ShaderEditing.CodeAssists.StartRequested = arg["--assist=".Length..];
    else if (arg.StartsWith("--select-to=", StringComparison.Ordinal))
    {
        string[] to = arg["--select-to=".Length..].Split(':');
        Xanadu.Host.Tools.ShaderEditing.CodeAssists.StartSelectTo = (int.Parse(to[0]), int.Parse(to[1]));
    }
    else if (arg.StartsWith("--link=", StringComparison.Ordinal))
    {
        string[] over = arg["--link=".Length..].Split(':');
        Xanadu.Host.Tools.ShaderEditing.LinkHover.StartAt = (int.Parse(over[0]), int.Parse(over[1]));
    }
    else if (arg == "--usages")
        Xanadu.Host.Tools.ShaderEditing.UsagesPopup.StartOpen = true;
    else if (arg == "--fill")
        Xanadu.Host.Tools.ShaderEditing.ShaderCodeEditor.FillPreview = new Rect2(0, 0, 1920, 1080);
    else if (arg.StartsWith("--resolution=", StringComparison.Ordinal))
    {
        string[] size = arg["--resolution=".Length..].Split('x');
        width = uint.Parse(size[0]);
        height = uint.Parse(size[1]);
    }
    else
        throw new ArgumentException($"Unknown argument: {arg}");
}

IdeAhead.Begin(open);
new ShaderToolApp(new HostWindowOptions(width, height, shot, frame), open, graph).Run();
