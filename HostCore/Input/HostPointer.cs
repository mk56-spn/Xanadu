using System.Linq;
using Friflo.Engine.ECS;
using MoonWorks.Input;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Host.Input;

/// <summary>
/// The mouse in the game's 1920×1080 design space, with the same latching as
/// Godot's pointer so a click between two frames is not lost. <c>XANADU_POINTER=x,y</c> holds it at a design pixel
/// for the run (hover shots: a tooltip, a lit row), the buttons still the mouse's; <c>XANADU_PRESSES=40,60:alt</c> adds a
/// one-frame left press on those frames, Alt held through the ones marked so (shots of a click); <c>XANADU_WHEEL=40:-3</c> turns the wheel that many
/// notches on that frame (up is positive).
/// </summary>
internal sealed class HostPointer(Mouse mouse, IKeyboardState keyboard) : IBlockingPointerInputSource, IWheelSource, IPointerHold
{
    private Vector2 _motion;
    private uint? _letGoAt;
    private readonly PointerLatch _latch = new();

    private static readonly Vector2? Pinned = ParsePinned(Environment.GetEnvironmentVariable("XANADU_POINTER"));

    private static Vector2? ParsePinned(string? text) =>
        text?.Split(',') is [var x, var y] && float.TryParse(x, System.Globalization.CultureInfo.InvariantCulture, out float px)
            && float.TryParse(y, System.Globalization.CultureInfo.InvariantCulture, out float py) ? new Vector2(px, py) : null;

    private static readonly (int Frame, bool Alt)[] Presses = ParsePresses(Environment.GetEnvironmentVariable("XANADU_PRESSES"));

    private static (int, bool)[] ParsePresses(string? text) =>
        [.. (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(press => press.Split(':'))
            .Where(press => int.TryParse(press[0], out _))
            .Select(press => (int.Parse(press[0]), press.Length > 1 && press[1] == "alt"))];

    private static readonly (int Frame, int Notches)[] Turns =
        [.. (Environment.GetEnvironmentVariable("XANADU_WHEEL") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(turn => turn.Split(':'))
            .Where(turn => turn.Length == 2 && int.TryParse(turn[0], out _) && int.TryParse(turn[1], out _))
            .Select(turn => (int.Parse(turn[0]), int.Parse(turn[1])))];

    private int _frame;
    private bool _scriptedAlt;

    private Vector2 Place => Pinned ?? mouse.Position * Scale;

    /// <summary>Window pixels to design pixels; the host sets it when the window size is known. The mouse keeps it for whoever reads its events.</summary>
    public Vector2 Scale { get => mouse.Scale; set => mouse.Scale = value; }

    /// <summary>
    /// Keeps the pointer in design pixels when the window is resized or made fullscreen: the frame is stretched to
    /// whatever size <paramref name="window"/> is now.
    /// </summary>
    public void Follow(MoonWorks.Window window, Vector2 design)
    {
        if (SDL3.SDL.SDL_GetWindowSize(window.Handle, out int width, out int height) && width > 0 && height > 0)
            Scale = design / new Vector2(width, height);
    }

    public bool Blocked => _latch.Blocked;

    /// <summary>Where the pointer is in design pixels, without touching the press latch.</summary>
    public Vector2 Position => Place;

    public void SetBlocked(bool blocked) => _latch.Blocked = blocked;

    public int Notches => Captured ? 0 : _latch.Notches;

    public bool Control => _latch.Control;

    public bool Shift => _latch.Shift;

    public int TakeWheel() => Captured ? 0 : _latch.TakeWheel();

    /// <summary>The raw pointer and wheel for <see cref="ShaderInput"/>, which still reads buttons and wheel while the mouse is captured.</summary>
    public ShaderSource ForShaders => field ??= new ShaderSource(this);

    /// <summary>Latches this frame's presses, wheel and motion, and takes or lets go of the mouse in <paramref name="window"/>
    /// (<see cref="Hold"/>); call once per update, before the systems.</summary>
    public void Poll(MoonWorks.Window window, EntityStore? entities = null)
    {
        Hold(window, entities);
        _frame++;
        _scriptedAlt = false;
        foreach ((int frame, bool alt) in Presses)
        {
            if (frame != _frame)
                continue;
            _scriptedAlt = alt;
            _latch.LatchPrimary();
        }
        foreach ((int frame, int notches) in Turns)
            if (frame == _frame)
                _latch.AddWheel(notches, control: false, shift: false);

        _motion += new Vector2(mouse.DeltaX * Scale.X, mouse.DeltaY * Scale.Y);
        if (mouse.LeftButton.IsPressed)
            _latch.LatchPrimary();
        if (mouse.RightButton.IsPressed)
            _latch.LatchSecondary();
        if (mouse.MiddleButton.IsPressed)
            _latch.LatchMiddle();
        if (mouse.Wheel != 0)
            _latch.AddWheel(
                mouse.Wheel,
                keyboard.IsPressed(Key.Ctrl) || keyboard.IsPressed(Key.Meta),
                keyboard.IsPressed(Key.Shift));
    }

    public void EndFrame() => _latch.EndFrame();

    public bool Captured { get; private set; }

    public Vector2 TakeMotion()
    {
        Vector2 motion = _motion;
        _motion = Vector2.Zero;
        return motion;
    }

    /// <summary>
    /// Takes the mouse while a stack holds it (<see cref="PointerHolds"/>), lets go when none does. Escape lets go too,
    /// and the mouse stays free until the stack takes it again.
    /// </summary>
    private void Hold(MoonWorks.Window window, EntityStore? entities)
    {
        (bool held, uint takes) = PointerHolds.Wanted();
        if (Captured && keyboard.IsPressed(Key.Escape))
            _letGoAt = takes;
        bool want = held && _letGoAt != takes;
        if (want == Captured)
            return;
        mouse.SetRelativeMode(window, want);
        Captured = want;
        if (!want || entities is null)
            return;
        foreach (Entity entity in entities.Query().AnyTags(Tags.Get<TextEditorFocused, TextFieldFocused>()).ToEntityList())
        {
            entity.RemoveTag<TextEditorFocused>();
            entity.RemoveTag<TextFieldFocused>();
        }
    }

    /// <summary>Whether the left button is down right now, without touching the press latch.</summary>
    public bool LeftDown => mouse.LeftButton.IsDown;

    public PointerInput Read() => Captured
        ? new PointerInput(Place, false, keyboard.IsPressed(Key.Shift), false, false,
            keyboard.IsPressed(Key.Ctrl) || keyboard.IsPressed(Key.Meta), keyboard.IsPressed(Key.Alt) || _scriptedAlt)
        : ReadRaw();

    private PointerInput ReadRaw() => _latch.Sample(
        Place,
        mouse.LeftButton.IsDown,
        mouse.RightButton.IsDown,
        mouse.MiddleButton.IsDown,
        keyboard.IsPressed(Key.Shift),
        keyboard.IsPressed(Key.Ctrl) || keyboard.IsPressed(Key.Meta),
        keyboard.IsPressed(Key.Alt) || _scriptedAlt);

    internal sealed class ShaderSource(HostPointer owner) : IPointerInputSource, IWheelSource
    {
        public PointerInput Read() => owner.ReadRaw();
        public int Notches => owner._latch.Notches;
        public bool Control => owner._latch.Control;
        public bool Shift => owner._latch.Shift;
        public int TakeWheel() => owner._latch.TakeWheel();
    }
}
