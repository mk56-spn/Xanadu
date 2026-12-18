using Xanadu.Core;
using MoonWorks.Graphics;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Run control for a canvas stack's preview: whether its graph runs. Running, its subtree
/// draws in the tree as any item does. Paused, the subtree is lifted out of the tree onto an offscreen root drawn into
/// a target only on the frames asked for (the one it was paused on, then each <see cref="Step"/>), and the square shows
/// that target: nothing of the stack runs in between, so its kept lists, histories and images hold still, and the
/// picture is the last frame it ran. Costs nothing while running. The stack runs on its own clock (<see cref="Clock"/>,
/// set on its material): real time while running, one fixed frame a step, held while paused, 0 after a reset.
/// <para>
/// Run to pass (<see cref="RunTo"/>) shows the paused frame stopped after one node of its plan: the stack starts again,
/// runs the frames before that one whole as fast as the GPU goes, then that one with a cut on its material
/// (<see cref="CanvasMaterial.Cut"/>), so every resource is as it stood after the node. Moving the cut runs it all again;
/// anything that runs on (a step, play, a seek) first runs the cut frame again whole, since a cut frame's state is half
/// of one.
/// </para>
/// </summary>
/// <param name="remake">Puts the last build in again as a new material, its kept state dropped (a reset).</param>
internal sealed class PreviewRun(CanvasRenderer renderer, Handle host, Handle subtree, Action remake) : IPreviewRun, IDisposable
{
    private Texture? _target;
    private Handle _still, _shown;
    private Rect2 _area;

    /// <summary>Where the square was when the target last drew: the still shows that part of it until it draws again.</summary>
    private Rect2 _drawn;

    /// <summary>Host frames until a paused square that moved or grew (expanded, a panel dragged) runs its frame again there.</summary>
    private int _settling;

    /// <summary>Paused frames still to run, one a host frame, and whether the offscreen root is being drawn.</summary>
    private int _left;
    private bool _drawing;

    /// <summary>Whether a material was ever put in: before one, nothing runs and nothing is counted.</summary>
    private bool _made;

    /// <summary>The time a stepped frame takes: one frame of the game's 240 Hz (<see cref="FrameTarget"/>).</summary>
    public const float FixedStep = 1f / FrameTarget.Hz;

    /// <summary>The most frames a seek runs (a minute of them): past it the clock stops short, not to hang the tool on a far scrub.</summary>
    public const int MostSeekFrames = 60 * FrameTarget.Hz;

    /// <summary>The longest frame a running stack is handed, so a hitch doesn't throw its simulation.</summary>
    public const float LongestStep = 0.1f;

    public bool Paused { get; private set; }

    /// <summary>The plan node the paused frame stops after; null while frames run whole.</summary>
    public int? Cut { get; private set; }

    /// <summary>With a cut: the frames run whole before the cut one.</summary>
    private long _cutBase;

    /// <summary>Play was pressed on a cut: the cut frame is run again whole first, then the stack plays.</summary>
    private bool _playAfter;

    /// <summary>Frames still to run as fast as the GPU goes (<see cref="RunFast"/>).</summary>
    public int Fast { get; private set; }

    public bool Busy => _left + Fast > 0;

    /// <summary>The material the stack runs as: each frame's clock is set on it.</summary>
    public CanvasMaterial? Material
    {
        get;
        set
        {
            field = value;
            value?.Clock = Clock;
        }
    }

    /// <summary>The frames the stack has run since the last reset.</summary>
    public long Ran { get; private set; }

    /// <summary>The stack's clock this frame: what its material runs on, and what the clip timeline shows.</summary>
    public MaterialClock Clock
    {
        get;
        private set
        {
            field = value;
            Material?.Clock = value;
        }
    }

    /// <summary>
    /// Once a frame, after this frame's asks (pause, step, a new material) and before it draws: whether the stack runs
    /// in it, paused, and the count of frames it ran.
    /// </summary>
    public void Tick(float delta)
    {
        EndCapture();
        if (!_made)
            return;
        if (!Paused)
        {
            Ran++;
            float dt = Math.Clamp(delta, 0, LongestStep);
            Clock = new MaterialClock(Clock.Time + dt, dt);
            return;
        }

        if (_settling > 0 && --_settling == 0)
            Redraw();
        bool runs = _left > 0 || Fast > 0;
        if (runs && _drawn != _area)
        {
            _drawn = _area;
            ShowStill();
        }
        if (runs != _drawing)
        {
            if (runs)
                renderer.AddOffscreen(subtree, _target!);
            else
                renderer.RemoveOffscreen(subtree);
            _drawing = runs;
        }

        if (!runs)
        {
            Clock = Clock with { Dt = 0 };
            if (_playAfter)
            {
                _playAfter = false;
                Play();
            }

            return;
        }
        if (_left > 0)
            _left--;
        else
            Fast--;
        Stepped();
    }

    private void Stepped()
    {
        Ran++;
        Clock = new MaterialClock(Clock.Time + FixedStep, FixedStep);
        // Only the last frame asked for is cut: the ones before it are the frames run whole up to it.
        Material?.Cut = _left + Fast == 0 ? Cut : null;
    }

    /// <summary>
    /// Shows the paused frame stopped after plan node <paramref name="node"/> (pausing first): the stack starts again and
    /// runs up to it, the frames before whole. Moving a cut keeps the frame it is in.
    /// </summary>
    public void RunTo(int node)
    {
        Pause();
        long before = Cut is null ? Math.Max(0, Ran + _left + Fast - 1) : _cutBase;
        remake();
        (Cut, _cutBase) = (Math.Max(0, node), before);
        Fast += (int)Math.Min(before, MostSeekFrames);
    }

    /// <summary>
    /// The paused frame again, drawn where the square is now: the stack starts again and runs up to the frame it was
    /// paused on (stopped at the same node, with a cut), as fast as the GPU goes. A paused frame only ever drew the part
    /// of the target the square covered then, so a square that moved or grew has nothing to show without it.
    /// </summary>
    private void Redraw()
    {
        if (Cut is { } cut)
        {
            long before = _cutBase;
            remake();
            (Cut, _cutBase) = (cut, before);
            Fast += (int)Math.Min(before, MostSeekFrames);
            return;
        }

        // remake() asks for the first frame itself (Made); the rest run fast.
        long frames = Ran + _left + Fast;
        remake();
        Fast += (int)Math.Clamp(frames - 1, 0, MostSeekFrames);
    }

    /// <summary>Ends a cut: the cut frame runs again whole, so whatever runs next starts from a whole frame.</summary>
    private bool EndCut()
    {
        if (Cut is null)
            return false;
        long before = _cutBase;
        remake();
        Fast += (int)Math.Min(before, MostSeekFrames);
        return true;
    }

    /// <summary>
    /// Runs the stack <paramref name="frames"/> more frames of its fixed step as fast as the GPU goes, then holds:
    /// one in the next host frame, the rest in the burst frames the host draws after it (<see cref="Burst"/>).
    /// </summary>
    public void RunFast(int frames)
    {
        Pause();
        EndCut();
        Fast += frames;
    }

    /// <summary>
    /// Puts the stack's clock at <paramref name="seconds"/>, paused: forward runs the frames between as fast as the GPU
    /// goes; backward starts again from 0 and runs up to it, since kept lists can't honestly go back. At most
    /// <see cref="MostSeekFrames"/> are run.
    /// </summary>
    public void Seek(double seconds)
    {
        Pause();
        EndCut();
        if (seconds < Due - FixedStep / 2)
            remake();
        int frames = (int)Math.Round((seconds - Due) / FixedStep);
        Fast += Math.Clamp(frames, 0, MostSeekFrames);
    }

    /// <summary>Where the clock will be once the frames asked for have run.</summary>
    private double Due => Clock.Time + (_left + Fast) * (double)FixedStep;

    /// <summary>Between the host's burst frames: whether one more is wanted, stepping the clock for it.</summary>
    public bool Burst()
    {
        if (!_drawing || Fast == 0)
            return false;
        Fast--;
        Stepped();
        return true;
    }

    /// <summary>Stops the stack: it runs this frame once more, offscreen, and the square holds that picture.</summary>
    public void Pause()
    {
        if (Paused)
            return;
        Paused = true;
        if (_capturing)
            renderer.RemoveOffscreen(subtree);
        MakeStill();

        CanvasServer.Current.SetParent(subtree, default);
        CanvasServer.Current.SetVisible(_still, true);
        Draw(1);
    }

    /// <summary>The target and the still, made the first time either is needed.</summary>
    private void MakeStill()
    {
        if (_target is not null)
            return;
        _target = renderer.CreateTarget("paused preview");
        _shown = renderer.Shown(_target);
        _still = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_still, host);
        _drawn = _area;
        ShowStill();
    }

    /// <summary>Whether the subtree draws into a capture's target this frame.</summary>
    private bool _capturing;

    /// <summary>
    /// The paused frame as the square shows it: the frame-sized target and the part of it the square covered when it
    /// last drew; null while running, or while paused frames are still being run.
    /// </summary>
    public (Texture Target, Rect2 Region)? Held => Paused && !_drawing && _left + Fast == 0 && _target is { } target ? (target, _drawn) : null;

    /// <summary>
    /// Draws the stack once more this frame into <paramref name="into"/>, placed by <paramref name="place"/>, for a
    /// readback: lifted out of the tree while running (it runs its frame there and nowhere else), the still showing
    /// <paramref name="uv"/> of <paramref name="shown"/> over the square meanwhile. Paused, it runs one more frame on
    /// the held clock. The next <see cref="Tick"/> puts it all back. False when it can't this frame: paused frames
    /// are being run, or a capture is under way.
    /// </summary>
    public bool Capture(Texture into, Handle shown, Rect2 uv, Transform2D place)
    {
        if (_capturing || _drawing || !_made)
            return false;
        MakeStill();
        CanvasServer.Current.SetParent(subtree, default);
        CanvasServer.Current.SetTransform(subtree, place);
        renderer.AddOffscreen(subtree, into);
        CanvasServer.Current.Clear(_still);
        CanvasServer.Current.AddTextureRegion(_still, _area, uv, Colors.White, shown);
        CanvasServer.Current.SetVisible(_still, true);
        _capturing = true;
        return true;
    }

    /// <summary>The frame after a capture: the subtree back where it runs, the still back on the paused frame.</summary>
    private void EndCapture()
    {
        if (!_capturing)
            return;
        _capturing = false;
        renderer.RemoveOffscreen(subtree);
        CanvasServer.Current.SetTransform(subtree, Transform2D.Identity);
        if (Paused)
        {
            ShowStill();
            return;
        }

        CanvasServer.Current.SetParent(subtree, host);
        CanvasServer.Current.SetVisible(_still, false);
    }

    /// <summary>Lets the stack run again, back in the tree.</summary>
    public void Play()
    {
        if (!Paused)
            return;
        if (EndCut())
        {
            _playAfter = true;
            return;
        }

        Paused = false;
        Fast = 0;
        if (_drawing)
            renderer.RemoveOffscreen(subtree);
        (_left, _drawing) = (0, false);
        CanvasServer.Current.SetParent(subtree, host);
        CanvasServer.Current.SetVisible(_still, false);
    }

    /// <summary>Paused, runs the stack <paramref name="frames"/> more frames; running, pauses it.</summary>
    public void Step(int frames = 1)
    {
        if (!Paused)
            Pause();
        else if (!EndCut())
            Draw(frames);
    }

    /// <summary>A new material was put in (a compile, or a reset): shown once if paused.</summary>
    public void Made()
    {
        _made = true;
        // A new compile's plan may not have the node: its frames run whole again.
        Cut = null;
        if (Paused)
            Draw(1);
    }

    /// <summary>Back to the start: the clock and the frame count at 0. The new material comes from <see cref="Made"/>.</summary>
    public void Restart() => (Ran, Clock, Fast, _left, Cut, _playAfter) = (0, default, 0, 0, null, false);

    private void Draw(int frames) => _left += frames;

    /// <summary>Where the square is: the still shows the same part of the frame-sized target.</summary>
    public void Place(Rect2 area)
    {
        if (area == _area)
            return;
        _area = area;
        if (_target is null)
            return;
        ShowStill();
        // Paused, wait for the square to stop moving (a drag moves it every frame), then draw the frame again there.
        if (Paused)
            _settling = 2;
    }

    /// <summary>The view on the square moved (panned or zoomed): paused, its frame runs again once the view settles.</summary>
    public void Viewed()
    {
        if (Paused)
            _settling = 2;
    }

    /// <summary>The still: the part of the target drawn last, stretched over the square until it draws again.</summary>
    private void ShowStill()
    {
        CanvasServer.Current.Clear(_still);
        var frame = new Vector2(_target!.Width, _target.Height);
        CanvasServer.Current.AddTextureRegion(_still, _area, new Rect2(_drawn.Position / frame, _drawn.Size / frame), Colors.White, _shown);
    }

    /// <summary>Lets go of the target and the still; <see cref="Play"/> first, so the subtree is back in the tree.</summary>
    public void Dispose()
    {
        EndCapture();
        if (_target is null)
            return;
        CanvasServer.Current.Free(_still);
        renderer.Textures.Remove(_shown.Id);
        _target.Dispose();
    }
}
