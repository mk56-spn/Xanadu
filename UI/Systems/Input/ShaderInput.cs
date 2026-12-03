using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xanadu.Core.Rendering;

namespace Xanadu.Ui.Systems.Input;

/// <summary>
/// The mouse and keyboard as every shader reads them (<c>ui.input</c>, the global <c>inputFrame</c>). Updates
/// gather edges and wheel notches; the renderer takes them once a frame, so none is lost when updates outrun frames.
/// </summary>
public sealed class ShaderInput(IPointerInputSource pointer, IWheelSource wheel, IKeyboardState keyboard, IPointerHold? hold = null)
{
    public const string Global = "inputFrame";

    // KeyCode (input.slang) in order: letters, digits, then the named keys.
    private static readonly Key[] Keys =
    [
        .. Run('A', 26), .. Run('0', 10),
        Key.Left, Key.Right, Key.Up, Key.Down, (Key)' ', Key.Enter, Key.Escape, Key.Tab,
        Key.Backspace, Key.Delete, Key.Home, Key.End, Key.Pageup, Key.Pagedown,
    ];

    private Frame _frame;
    private uint _held, _pressed, _released;
    private float _notches;

    public static int Stride => Marshal.SizeOf<Frame>();

    /// <summary>Declares the global; its writer then runs once a frame.</summary>
    public void Declare() => ShaderGlobals.Declare(Global, Stride, Write);

    /// <summary>Gathers this update's input; call before the systems, which take the wheel.</summary>
    public void Poll()
    {
        PointerInput input = pointer.Read();
        uint held = (input.Pressed ? 1u : 0) | (input.SecondaryPressed ? 2u : 0) | (input.Middle ? 4u : 0);
        uint pressed = held & ~_held;
        _pressed |= pressed;
        _released |= _held & ~held;
        _held = held;
        _notches += wheel.Notches;
        _frame.At = input.Position;
        if (pressed != 0)
            _frame.PressedAt = input.Position;

        ulong down = 0;
        if (!HostPlatform.TextEntry.Claimed)
        {
            for (int k = 0; k < Keys.Length; k++)
                if (keyboard.IsPressed(Keys[k]))
                    down |= 1UL << k;
        }
        _frame.KeysPressed |= down & ~_frame.KeysHeld;
        _frame.KeysHeld = down;
        _frame.Modifiers = (input.Shift ? 1u : 0) | (input.Ctrl ? 2u : 0) | (keyboard.IsPressed(Key.Alt) ? 4u : 0);
        if (hold is null)
            return;
        _frame.Moved += hold.TakeMotion();
        _frame.Captured = hold.Captured ? 1u : 0;
    }

    private static IEnumerable<Key> Run(char first, int count) => Enumerable.Range(first, count).Select(c => (Key)c);

    private void Write(ShaderGlobal global)
    {
        _frame.Buttons = _held | _pressed << 8 | _released << 16;
        _frame.Wheel = new Vector2(_notches, _frame.Wheel.Y + _notches);
        // Unchanged, the GPU keeps what it has: nothing is sent for a resting mouse.
        if (global.Count == 0 || !MemoryMarshal.AsBytes(new ReadOnlySpan<Frame>(in _frame)).SequenceEqual(global.Bytes))
            global.Write(_frame);
        _pressed = _released = 0;
        _notches = 0;
        _frame.KeysPressed = 0;
        _frame.Moved = Vector2.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Frame
    {
        public Vector2 At;
        public Vector2 PressedAt;
        public Vector2 Wheel;
        public uint Buttons;
        public uint Modifiers;
        public ulong KeysHeld;
        public ulong KeysPressed;
        public Vector2 Moved;
        public uint Captured;
        public uint Unused;
    }
}
