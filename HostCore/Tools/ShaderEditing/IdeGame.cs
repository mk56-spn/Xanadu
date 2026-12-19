using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The running game (Docs/engine.md §1.4, step 3): one Spine world the IDE runs beside its code, its own thing with its
/// own transport (<see cref="WorldRun"/>), not the preview of whichever file is open. The first Spine stack shown
/// becomes the game; its recompiles keep its world. Another Spine stack opened leaves the game running and waits
/// (<see cref="Waiting"/>) until it is asked to play (<see cref="PlayWaiting"/>). A canvas stack's preview covers
/// the game, which holds unseen until a Spine stack is shown again. Editors come and go; the game outlives them, its
/// picture hung under whichever shows it (<see cref="Hang"/>).
/// </summary>
internal sealed class IdeGame : IDisposable
{
    /// <summary>Where the picture hangs between editors: nothing draws it there.</summary>
    private readonly Handle _holder;

    public IdeGame(CanvasRenderer renderer)
    {
        _holder = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetVisible(_holder, false);
        Preview = new SpinePreview(renderer, _holder);
    }

    public SpinePreview Preview { get; }

    /// <summary>The IDE's world, which every ask of the game goes through (its transport, its keys, the palette's).</summary>
    public IdeWorld? Requests { get; set; }

    /// <summary>The stack the game runs (its path); null before one ran.</summary>
    public string? Stack { get; private set; }

    /// <summary>A Spine stack shown while another is the game: its path and plan, which <see cref="PlayWaiting"/> runs.</summary>
    public (string Stack, SpinePlan Plan)? Waiting { get; private set; }

    /// <summary>
    /// <paramref name="stack"/> built <paramref name="plan"/>: the game's own stack (or the first) runs it, keeping its
    /// world; another waits. Returns the bar's words.
    /// </summary>
    public string Show(string stack, SpinePlan plan)
    {
        if (_claim == stack)
        {
            _claim = null;
            Waiting = (stack, plan);
            PlayWaiting();
            return " · spine";
        }
        // The game's stack renamed, moved or deleted: the one shown takes its place.
        if (Stack is { } running && running != stack && ShaderStacks.Store.IsStack(running))
        {
            Waiting = (stack, plan);
            Preview.Covered = false;
            return $" · spine · not the game ({Name(running)})";
        }
        Waiting = null;
        bool first = Stack is null;
        // The game's own stack renamed or moved: its world goes by the names the move gave its tag and systems.
        if (Stack is { } was && was != stack && SpineMove.Between(was, stack, folder: false) is { } move)
            plan = plan with { Renamed = move.Renames() };
        Stack = stack;
        string? kept = Preview.Show(plan, keep: !first);
        return kept is null ? " · spine" : $" · spine · {kept}";
    }

    /// <summary>A stack just made: <paramref name="stack"/>, when first shown, becomes the game, as PLAY would make it.</summary>
    public void Claim(string stack) => _claim = stack;

    private string? _claim;

    /// <summary>The stack waiting becomes the game, its world started fresh and playing.</summary>
    public bool PlayWaiting()
    {
        if (Waiting is not var (stack, plan))
            return false;
        Waiting = null;
        Stack = stack;
        Preview.Show(plan, keep: false);
        Preview.Run.Play();
        return true;
    }

    /// <summary>An editor shows the game: its picture under <paramref name="item"/>.</summary>
    public void Hang(Handle item) => Preview.Hang(item);

    /// <summary>The editor that showed it goes: the game holds on, hung nowhere, until the next shows it.</summary>
    public void Unhang()
    {
        Preview.Hang(_holder);
        Waiting = null;
    }

    /// <summary>A stack's name for the bar: its path past <c>Spine/</c>.</summary>
    public static string Name(string stack)
    {
        int at = stack.IndexOf("Spine/", StringComparison.Ordinal);
        return (at < 0 ? stack : stack[(at + "Spine/".Length)..]).TrimEnd('/');
    }

    public void Dispose()
    {
        Preview.Dispose();
        CanvasServer.Current.Free(_holder);
    }
}
