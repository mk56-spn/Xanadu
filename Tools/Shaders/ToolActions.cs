using System.Collections.Generic;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>The tool's buttons as the action palette lists them (Ctrl+Shift+A): what each does, by name.</summary>
internal static class ToolActions
{
    private static readonly (ToolCommand Command, string Name, string Keys)[] Named =
    [
        (ToolCommand.Save, "Save stack", "Ctrl+S"),
        (ToolCommand.Revert, "Revert stack to saved", ""),
        (ToolCommand.Browse, "Browse all shaders", ""),
        (ToolCommand.Code, "Show code", ""),
        (ToolCommand.Graph, "Show render graph", ""),
        (ToolCommand.Spirv, "Show SPIR-V", ""),
        (ToolCommand.Triangles, "Toggle triangles overlay", ""),
        (ToolCommand.Uv, "Toggle UV overlay", ""),
        (ToolCommand.Inspect, "Toggle pixel inspector", ""),
        (ToolCommand.Undefined, "Toggle undefined-behaviour map", ""),
        (ToolCommand.Values, "Toggle value map of the caret's line", ""),
        (ToolCommand.Cost, "Toggle per-pixel cost map", ""),
        (ToolCommand.Compare, "Toggle compare with saved", "Ctrl+Alt+D"),
        (ToolCommand.Swap, "Swap compare sides", "Ctrl+Alt+Shift+D"),
        (ToolCommand.SaveData, "Save buffer pools to their data files", ""),
        (ToolCommand.Shot, "Save preview as PNG", "Shift+F12"),
        (ToolCommand.ShotLarge, "Save preview as PNG, 3840 wide", "Ctrl+Shift+F12"),
        (ToolCommand.Docs, "Open the manual on what the caret is in", "Ctrl+M"),
        (ToolCommand.Pause, "Pause or play", ""),
        (ToolCommand.Step, "Step one frame", ""),
        (ToolCommand.RunFast, "Run 10 seconds", ""),
        (ToolCommand.Reset, "Reset the run", ""),
        (ToolCommand.Replay, "Replay the run from reset", ""),
        (ToolCommand.Tape, "Save the run's input as a tape", ""),
        (ToolCommand.Rewind, "Go back a second of the run", ""),
        (ToolCommand.BackFrame, "Go back one frame of the run", ""),
        (ToolCommand.Snap, "Keep the world's state", ""),
        (ToolCommand.Restore, "Put the kept state back", ""),
        (ToolCommand.EditScene, "Edit the scene (hold it still)", ""),
        (ToolCommand.PlayScene, "Play from a snapshot of the edited scene", ""),
        (ToolCommand.StopScene, "Stop and put the edited scene back", ""),
        (ToolCommand.SaveScene, "Save the scene to its .xscene file", ""),
        (ToolCommand.WorldUndo, "Undo the world edit", "Ctrl+Z"),
        (ToolCommand.WorldRedo, "Redo the world edit", "Ctrl+Shift+Z"),
        (ToolCommand.WorldDelete, "Delete the picked entity and its subtree", "Delete"),
        (ToolCommand.WorldDuplicate, "Duplicate the picked entity and its subtree", "Ctrl+D"),
        (ToolCommand.NodeBack, "Run to the node before", ""),
        (ToolCommand.NodeOn, "Run to the node after", ""),
        (ToolCommand.Fixture, "Next fixture", ""),
        (ToolCommand.Project, "Open a project", ""),
        (ToolCommand.Look, "Change the look", ""),
        (ToolCommand.Explorer, "Show explorer", ""),
        (ToolCommand.Resources, "Show resources", ""),
        (ToolCommand.Data, "Show data dock", ""),
        (ToolCommand.Perf, "Show perf dock", ""),
        (ToolCommand.Timeline, "Show timeline", ""),
        (ToolCommand.Output, "Show output dock", ""),
    ];

    /// <summary>Every button's action, done by <paramref name="press"/> as if the button were pressed.</summary>
    public static IReadOnlyList<PickItem> All(Action<ToolCommand> press)
    {
        var items = new List<PickItem>(Named.Length);
        foreach ((ToolCommand command, string name, string keys) in Named)
            items.Add(new PickItem(name, keys, "action", () => press(command)));
        return items;
    }
}
