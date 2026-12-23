using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>The tool's commands that are asks of the IDE's world (<see cref="IdeRequest"/>), both ways.</summary>
internal static class IdeVerbs
{
    private static readonly (ToolCommand Command, uint Verb)[] Pairs =
    [
        (ToolCommand.Pause, IdeRequest.Toggle), (ToolCommand.Step, IdeRequest.Step), (ToolCommand.RunFast, IdeRequest.Fast),
        (ToolCommand.Rewind, IdeRequest.BackSecond), (ToolCommand.BackFrame, IdeRequest.BackFrame), (ToolCommand.Replay, IdeRequest.Replay),
        (ToolCommand.Snap, IdeRequest.Snap), (ToolCommand.Restore, IdeRequest.Restore), (ToolCommand.Reset, IdeRequest.Reset),
        (ToolCommand.Tape, IdeRequest.Tape), (ToolCommand.PlayOpen, IdeRequest.PlayWaiting), (ToolCommand.EditScene, IdeRequest.Edit),
        (ToolCommand.PlayScene, IdeRequest.Play), (ToolCommand.StopScene, IdeRequest.Stop), (ToolCommand.SaveScene, IdeRequest.SaveScene),
        (ToolCommand.NodeBack, IdeRequest.NodeBack), (ToolCommand.NodeOn, IdeRequest.NodeOn), (ToolCommand.Fixture, IdeRequest.Fixture),
        (ToolCommand.Triangles, IdeRequest.Triangles), (ToolCommand.Uv, IdeRequest.Uv), (ToolCommand.Inspect, IdeRequest.Inspect),
        (ToolCommand.Undefined, IdeRequest.Undefined), (ToolCommand.Values, IdeRequest.Values), (ToolCommand.Cost, IdeRequest.Cost),
        (ToolCommand.Compare, IdeRequest.Compare), (ToolCommand.SizeFit, IdeRequest.SizeFit), (ToolCommand.SizeFull, IdeRequest.SizeFull),
        (ToolCommand.SizeHalf, IdeRequest.SizeHalf), (ToolCommand.SizeQuarter, IdeRequest.SizeQuarter),
        (ToolCommand.WorldUndo, IdeRequest.Undo), (ToolCommand.WorldRedo, IdeRequest.Redo), (ToolCommand.WorldDelete, IdeRequest.Delete),
        (ToolCommand.WorldDuplicate, IdeRequest.Duplicate), (ToolCommand.Search, IdeRequest.SearchAll), (ToolCommand.Look, IdeRequest.OpenLook),
        (ToolCommand.Revert, IdeRequest.RevertCode), (ToolCommand.Save, IdeRequest.SaveCode), (ToolCommand.Browse, IdeRequest.Browse),
        (ToolCommand.Shot, IdeRequest.SavePicture), (ToolCommand.SaveData, IdeRequest.SaveData), (ToolCommand.Code, IdeRequest.ShowCode),
        (ToolCommand.Graph, IdeRequest.ShowGraph), (ToolCommand.Spirv, IdeRequest.ShowSpirv),
    ];

    /// <summary>The command an ask's verb carries out; null for one that is no command (a seek, a hold, a world file).</summary>
    public static ToolCommand? CommandOf(uint verb)
    {
        foreach ((ToolCommand command, uint each) in Pairs)
            if (each == verb)
                return command;
        return null;
    }

    /// <summary>
    /// The verb a transport command is asked by: the run's own and the world's edits, which only the IDE's world asks (from its buttons, its
    /// keys, or passed on for the palette and scripts); null for the tool's other commands, done where they are pressed.
    /// </summary>
    public static uint? TransportVerb(ToolCommand command)
    {
        foreach ((ToolCommand each, uint verb) in Pairs)
            if (each == command && verb is < IdeRequest.Triangles or >= IdeRequest.Undo and <= IdeRequest.Duplicate)
                return verb;
        return null;
    }
}
