using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Run control for a preview: whether what it shows runs, and which of its frames. A canvas stack's is
/// <see cref="PreviewRun"/>, a GPU world's <see cref="WorldRun"/>; the run strip, the timeline and the plan act on either.
/// </summary>
internal interface IPreviewRun
{
    bool Paused { get; }

    /// <summary>The plan node the paused frame stops after; null while frames run whole.</summary>
    int? Cut { get; }

    /// <summary>Frames still to run as fast as the GPU goes (<see cref="RunFast"/>).</summary>
    int Fast { get; }

    /// <summary>Whether frames asked for while paused still have to run.</summary>
    bool Busy { get; }

    /// <summary>The frames run since the last reset.</summary>
    long Ran { get; }

    /// <summary>The clock the last frame ran on.</summary>
    MaterialClock Clock { get; }

    /// <summary>How often it may run a frame: a preview too heavy for the editor's own frames is held back.</summary>
    PreviewPace Pace { get; }

    /// <summary>Holds the picture after one more frame.</summary>
    void Pause();

    void Play();

    /// <summary>Paused, runs <paramref name="frames"/> more frames; running, pauses.</summary>
    void Step(int frames = 1);

    /// <summary>Runs <paramref name="frames"/> more frames of the fixed step as fast as the GPU goes, then holds.</summary>
    void RunFast(int frames);

    /// <summary>Puts the clock at <paramref name="seconds"/>, paused.</summary>
    void Seek(double seconds);

    /// <summary>Shows the paused frame stopped after plan node <paramref name="node"/> (pausing first).</summary>
    void RunTo(int node);

    /// <summary>Between the host's burst frames: whether one more is wanted, which the next draw runs.</summary>
    bool Burst();
}
