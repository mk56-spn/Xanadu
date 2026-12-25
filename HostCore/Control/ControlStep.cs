using System.Collections.Generic;
using System.Linq;
using MoonWorks;
using MoonWorks.Input;
using SDL3;

namespace Xanadu.Host.Control;

/// <summary>
/// One thing a hand does, given to the exe as SDL events over some frames (<see cref="GivenInput"/>). Places are design
/// pixels, 1920×1080, which are a full screenshot's.
/// </summary>
/// <param name="Do"><c>move</c>, <c>click</c>, <c>press</c> and <c>release</c> (a button, held between them), <c>drag</c>,
/// <c>wheel</c>, <c>key</c>, <c>text</c> or <c>wait</c>.</param>
/// <param name="At">Where; the pointer stays where it is without it.</param>
/// <param name="To">Where a drag ends.</param>
/// <param name="Button"><c>left</c> (the default), <c>right</c> or <c>middle</c>.</param>
/// <param name="Count">How many clicks or key presses in a row; one by default.</param>
/// <param name="Notches">How far the wheel turns; up is positive.</param>
/// <param name="Key">The key by SDL's name for it, with what is held as it is pressed: <c>Ctrl+Shift+Z</c>, <c>F5</c>, <c>Return</c>.</param>
/// <param name="Hold">What is held during a mouse step: <c>Ctrl</c>, <c>Shift+Alt</c>.</param>
/// <param name="Ms">How long a wait is.</param>
internal sealed record ControlStep(string Do, float[]? At, float[]? To, string? Button, int? Count, int Notches, string? Key, string? Hold, string? Text, int Ms)
{
    /// <summary>Frames a button or a key stays as it is: a hand can't be quicker than two.</summary>
    private const int Beat = 2;

    /// <summary>Frames a drag takes to get there.</summary>
    private const int Moving = 12;

    /// <summary>Does it in <paramref name="window"/>, a frame between one yield and the next. <paramref name="scale"/> is design pixels to a window's.</summary>
    /// <exception cref="ArgumentException">It makes no sense; nothing was done then.</exception>
    public IEnumerable<int> Run(Game game, Vector2 scale)
    {
        Window window = game.MainWindow;
        Mouse mouse = game.Inputs.Mouse;
        Vector2 at = At is null ? mouse.Position : Place(At, scale);
        ScanCode[] held = Keys(Hold);
        MouseButtonCode button = Button switch
        {
            null or "left" => MouseButtonCode.Left,
            "right" => MouseButtonCode.Right,
            "middle" => MouseButtonCode.Middle,
            _ => throw new ArgumentException($"no mouse button is called {Button}"),
        };
        return Do switch
        {
            "move" => Moved(),
            "click" => Holding(Clicks()),
            "press" => Pressed(true),
            "release" => Pressed(false),
            "drag" => Holding(Drag(Place(To ?? throw new ArgumentException("a drag needs a place to go to"), scale))),
            "wheel" => Holding(Turn()),
            "key" => Chord(Keys(Key ?? throw new ArgumentException("which key?"))),
            "text" => Type(game, Text ?? throw new ArgumentException("what text?")),
            "wait" => Wait(Ms),
            _ => throw new ArgumentException($"no step is called {Do}"),
        };

        IEnumerable<int> Moved()
        {
            GivenInput.Move(window, at);
            yield return Beat;
        }

        IEnumerable<int> Holding(IEnumerable<int> step)
        {
            GivenInput.Move(window, at);
            foreach (ScanCode key in held)
                GivenInput.Key(window, key, down: true);
            yield return Beat;
            foreach (int frames in step)
                yield return frames;
            foreach (ScanCode key in held.Reverse())
                GivenInput.Key(window, key, down: false);
            yield return Beat;
        }

        IEnumerable<int> Clicks()
        {
            for (int i = 0; i < Math.Clamp(Count ?? 1, 1, 100); i++)
            {
                GivenInput.Button(window, button, down: true, at);
                yield return Beat;
                GivenInput.Button(window, button, down: false, at);
                yield return Beat;
            }
        }

        IEnumerable<int> Pressed(bool down)
        {
            GivenInput.Move(window, at);
            yield return Beat;
            GivenInput.Button(window, button, down, at);
            yield return Beat;
        }

        IEnumerable<int> Drag(Vector2 to)
        {
            GivenInput.Button(window, button, down: true, at);
            yield return Beat;
            for (int i = 1; i <= Moving; i++)
            {
                GivenInput.Move(window, Vector2.Lerp(at, to, i / (float)Moving));
                yield return 1;
            }
            yield return Beat;
            GivenInput.Button(window, button, down: false, to);
            yield return Beat;
        }

        // A notch at a time, as a wheel gives them.
        IEnumerable<int> Turn()
        {
            for (int i = 0; i < Math.Min(Math.Abs(Notches), 200); i++)
            {
                GivenInput.Wheel(window, Math.Sign(Notches), at);
                yield return Beat;
            }
        }

        IEnumerable<int> Chord(ScanCode[] keys)
        {
            foreach (ScanCode key in keys[..^1])
                GivenInput.Key(window, key, down: true);
            yield return Beat;
            for (int i = 0; i < Math.Clamp(Count ?? 1, 1, 100); i++)
            {
                GivenInput.Key(window, keys[^1], down: true);
                yield return Beat;
                GivenInput.Key(window, keys[^1], down: false);
                yield return Beat;
            }
            foreach (ScanCode key in keys[..^1].Reverse())
                GivenInput.Key(window, key, down: false);
            yield return Beat;
        }
    }

    private static IEnumerable<int> Wait(int ms)
    {
        long until = Environment.TickCount64 + Math.Clamp(ms, 0, 60_000);
        while (Environment.TickCount64 < until)
            yield return 1;
    }

    /// <summary>A letter at a time, its key pressed with it where the keyboard has one, as typing does.</summary>
    private static IEnumerable<int> Type(Game game, string text)
    {
        foreach (System.Text.Rune letter in text.EnumerateRunes())
        {
            ScanCode key = KeyOf(letter.Value, out bool shift);
            if (shift)
                GivenInput.Key(game.MainWindow, ScanCode.LeftShift, down: true);
            if (key != ScanCode.Unknown)
                GivenInput.Key(game.MainWindow, key, down: true);
            game.GiveText(letter.ToString());
            yield return Beat;
            if (key != ScanCode.Unknown)
                GivenInput.Key(game.MainWindow, key, down: false);
            if (shift)
                GivenInput.Key(game.MainWindow, ScanCode.LeftShift, down: false);
            yield return 1;
        }
    }

    /// <summary>The key that types <paramref name="letter"/>, and whether Shift is held for it; <see cref="ScanCode.Unknown"/> if none does.</summary>
    private static unsafe ScanCode KeyOf(int letter, out bool shift)
    {
        SDL.SDL_Keymod held = default;
        var key = (ScanCode)SDL.SDL_GetScancodeFromKey((uint)letter, (nint)(&held));
        shift = (held & SDL.SDL_Keymod.SDL_KMOD_SHIFT) != 0;
        return key;
    }

    private static Vector2 Place(float[] at, Vector2 scale) => at is [>= 0f and < 1920f, >= 0f and < 1080f]
        ? new Vector2(at[0], at[1]) / scale
        : throw new ArgumentException($"[{string.Join(", ", at)}] isn't a place on the 1920x1080 frame");

    private static ScanCode[] Keys(string? chord) => chord is null ? [] : [.. chord.Split('+').Select(name => name.ToLowerInvariant() switch
    {
        "ctrl" => ScanCode.LeftControl,
        "shift" => ScanCode.LeftShift,
        "alt" => ScanCode.LeftAlt,
        "enter" => ScanCode.Return,
        "esc" => ScanCode.Escape,
        [>= '0' and <= '9'] digit => Enum.Parse<ScanCode>("D" + digit),
        _ when !char.IsDigit(name.FirstOrDefault('0')) && Enum.TryParse(name, ignoreCase: true, out ScanCode key) => key,
        _ => throw new ArgumentException($"no key is called '{name}'"),
    })];
}
