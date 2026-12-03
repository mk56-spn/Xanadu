namespace Xanadu.Ui.Systems.Ui;

/// <summary>Work the host does behind the scenes (shaders building), for the bar along the bottom.</summary>
public interface IBackgroundWork
{
    /// <summary>Jobs finished and jobs asked for since the queue was last empty; the bar hides when they match.</summary>
    (int Done, int Total) Progress { get; }

    /// <summary>What is being worked on now, for the bar's text; empty when nothing is.</summary>
    string Current { get; }

    /// <summary>What the frame is waiting on right now (it was asked for before the queue got to it); null when nothing.</summary>
    string? Waiting { get; }
}
