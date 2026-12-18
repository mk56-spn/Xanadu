using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>The tool's commands that are asks of the IDE's world (<see cref="IdeAsk"/>), both ways.</summary>
internal static class IdeVerbs
{
    private static readonly (ToolCommand Command, uint Verb)[] Pairs =
    [
        (ToolCommand.Pause, IdeAsk.Toggle), (ToolCommand.Step, IdeAsk.Step), (ToolCommand.RunFast, IdeAsk.Fast),
        (ToolCommand.Rewind, IdeAsk.BackSecond), (ToolCommand.BackFrame, IdeAsk.BackFrame), (ToolCommand.Replay, IdeAsk.Replay),
        (ToolCommand.Snap, IdeAsk.Snap), (ToolCommand.Restore, IdeAsk.Restore), (ToolCommand.Reset, IdeAsk.Reset),
        (ToolCommand.Tape, IdeAsk.Tape), (ToolCommand.PlayOpen, IdeAsk.PlayWaiting), (ToolCommand.EditScene, IdeAsk.Edit),
        (ToolCommand.PlayScene, IdeAsk.Play), (ToolCommand.StopScene, IdeAsk.Stop), (ToolCommand.SaveScene, IdeAsk.SaveScene),
        (ToolCommand.NodeBack, IdeAsk.NodeBack), (ToolCommand.NodeOn, IdeAsk.NodeOn), (ToolCommand.Fixture, IdeAsk.Fixture),
        (ToolCommand.Triangles, IdeAsk.Triangles), (ToolCommand.Uv, IdeAsk.Uv), (ToolCommand.Inspect, IdeAsk.Inspect),
        (ToolCommand.Undefined, IdeAsk.Undefined), (ToolCommand.Values, IdeAsk.Values), (ToolCommand.Cost, IdeAsk.Cost),
        (ToolCommand.Compare, IdeAsk.Compare), (ToolCommand.SizeFit, IdeAsk.SizeFit), (ToolCommand.SizeFull, IdeAsk.SizeFull),
        (ToolCommand.SizeHalf, IdeAsk.SizeHalf), (ToolCommand.SizeQuarter, IdeAsk.SizeQuarter),
        (ToolCommand.WorldUndo, IdeAsk.Undo), (ToolCommand.WorldRedo, IdeAsk.Redo), (ToolCommand.WorldDelete, IdeAsk.Delete),
        (ToolCommand.WorldDuplicate, IdeAsk.Duplicate),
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
            if (each == command && (verb < IdeAsk.Triangles || verb >= IdeAsk.Undo))
                return verb;
        return null;
    }
}
