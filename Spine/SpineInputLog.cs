using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using MoonWorks.Input;

namespace Xanadu.Spine;

/// <summary>
/// What the player did and a world hasn't been told yet, each at its own time: keys and buttons going down and up, and the
/// pointer's way. It waits here until a frame takes it (<see cref="Give"/>), so one that runs no world loses nothing. A world
/// hears of every key it saw go down going up again, also when it loses the keyboard first.
/// </summary>
public sealed class SpineInputLog
{
    private readonly record struct Button(uint Code, bool Down, long At, Vector2 Pointer);
    private readonly record struct Move(Vector2 To, long At);

    private readonly List<Button> _buttons = [];
    private readonly List<Move> _moves = [];

    /// <summary>What the world was told is down, or will be.</summary>
    private readonly HashSet<uint> _down = [];
    private long _readAt = long.MinValue;

    /// <summary>Where the pointer was last.</summary>
    private Vector2 _pointer;

    /// <summary>
    /// Takes in what one read of the input brought, all that happened before <paramref name="readAt"/>. Keys and pads go down
    /// only while <paramref name="keys"/>, the pointer's buttons only while <paramref name="buttons"/>.
    /// <paramref name="onTarget"/> carries a place in the window onto the world's target.
    /// </summary>
    public void Take(IReadOnlyList<TimedInput> events, long readAt, Func<Vector2, Vector2> onTarget, bool keys, bool buttons)
    {
        if (readAt == _readAt)
            return;
        _readAt = readAt;
        foreach (TimedInput input in events)
        {
            _pointer = onTarget(input.Pointer);
            if (input.Change == InputChange.Move)
                _moves.Add(new Move(_pointer, input.At));
            else if (input.Device != InputDevice.Mouse || input.Index < 3)
                Turn(CodeOf(input), input.Change == InputChange.Down, input.At, input.Device == InputDevice.Mouse ? buttons : keys);
        }
        foreach (uint code in _down.Where(code => !(IsPointer(code) ? buttons : keys)).ToArray())
            Turn(code, false, readAt, true);
    }

    private void Turn(uint code, bool down, long at, bool heard)
    {
        if (down ? !heard || !_down.Add(code) : !_down.Remove(code))
            return;
        _buttons.Add(new Button(code, down, at, _pointer));
    }

    /// <summary>
    /// Forgets what waits: the world is held, and none of it is meant for it when it goes on. What it saw go down before still
    /// comes up.
    /// </summary>
    public void Drop()
    {
        _moves.Clear();
        var unseen = new HashSet<uint>();
        _buttons.RemoveAll(button => button.Down ? unseen.Add(button.Code) : unseen.Remove(button.Code));
        _down.ExceptWith(unseen);
    }

    /// <summary>
    /// What a frame is told, oldest first: how long before <paramref name="at"/>, when its input was read, and where
    /// <paramref name="song"/> says the music was then. Buttons beyond <see cref="SpineButtonRow.Most"/> wait for the next
    /// frame; a way longer than <see cref="SpineMoveRow.Most"/> is thinned evenly, to its last place.
    /// </summary>
    public (SpineButtonRow[] Buttons, SpineMoveRow[] Moves) Give(long at, Func<long, (float Seconds, uint Command)> song)
    {
        var buttons = new SpineButtonRow[Math.Min(_buttons.Count, SpineButtonRow.Most)];
        for (int i = 0; i < buttons.Length; i++)
        {
            Button button = _buttons[i];
            (float seconds, uint command) = song(button.At);
            buttons[i] = new SpineButtonRow(button.Pointer, button.Code, button.Down ? 1u : 0u, Ago(button.At), seconds, command);
        }
        _buttons.RemoveRange(0, buttons.Length);

        int step = (_moves.Count + SpineMoveRow.Most - 1) / SpineMoveRow.Most;
        var moves = new SpineMoveRow[step == 0 ? 0 : (_moves.Count + step - 1) / step];
        for (int i = 0; i < moves.Length; i++)
        {
            Move move = _moves[_moves.Count - 1 - (moves.Length - 1 - i) * step];
            (float seconds, uint command) = song(move.At);
            moves[i] = new SpineMoveRow(move.To, Ago(move.At), seconds, command);
        }
        _moves.Clear();
        return (buttons, moves);

        float Ago(long then) => (float)(Math.Max(at - then, 0) / (double)Stopwatch.Frequency);
    }

    private static bool IsPointer(uint code) => code is >= SpineButtonRow.PointerCodes and < SpineButtonRow.PadCodes;

    private static uint CodeOf(TimedInput input) => (uint)input.Index + input.Device switch
    {
        InputDevice.Mouse => SpineButtonRow.PointerCodes,
        InputDevice.Gamepad => SpineButtonRow.PadCodes,
        _ => 0u,
    };
}

/// <summary>
/// A key or button that went down or up, as <c>ButtonChange</c> in <c>engine.input</c>: where the pointer was on the target,
/// what it was (a key's scancode, <see cref="PointerCodes"/> + 0 left, 1 middle, 2 right, or <see cref="PadCodes"/> + a pad
/// button's code), how many seconds before the frame's input was read, and where the music was then, after the world's
/// command number <paramref name="SongCommand"/>.
/// </summary>
public readonly record struct SpineButtonRow(Vector2 Pointer, uint Code, uint Down, float Ago, float SongTime, uint SongCommand)
{
    /// <summary>The most a frame sends: the inbox's size.</summary>
    internal const int Most = 64;

    public const uint PointerCodes = 512, PadCodes = 1024;
}

/// <summary>A place the pointer came to, as <c>PointerMove</c> in <c>engine.input</c>, timed as a <see cref="SpineButtonRow"/> is.</summary>
public readonly record struct SpineMoveRow(Vector2 To, float Ago, float SongTime, uint SongCommand)
{
    /// <summary>The most a frame sends: the inbox's size. A mouse that reports 1000 times a second fills it in a quarter of one.</summary>
    internal const int Most = 256;
}
