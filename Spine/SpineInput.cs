using System.Linq;
using System.Numerics;
using MoonWorks.Input;
using Xanadu.GpuBridge;

namespace Xanadu.Spine;

/// <summary>
/// What the player does this frame, sent to a world's <c>engine.input</c> inboxes. Only the raw state is sent: a bit for
/// every key held (by SDL scancode, as MoonWorks numbers <see cref="ScanCode"/>), and the pointer on the world's target
/// with its buttons held and the wheel. The GPU works out what was pressed or let go (<c>input_ingest</c>). A plan
/// without <c>engine.input</c> ignores both.
/// </summary>
public static class SpineInput
{
    /// <summary>Words of held-key bits: 256 scancodes, as <c>InputKeyWords</c> in <c>engine.input</c>.</summary>
    private const int KeyWords = 8;

    /// <summary>The pointer row, as <c>InputPointer</c> in <c>engine.input</c>: where on the target, buttons held, wheel.</summary>
    private readonly record struct PointerRow(Vector2 At, uint Held, int Wheel);

    private static readonly InboxId<uint> Keys = new("inputKeys");
    private static readonly InboxId<PointerRow> Pointer = new("inputPointer");
    private static readonly ScanCode[] Codes = [.. Enum.GetValues<ScanCode>().Where(c => c > ScanCode.Unknown && (int)c < KeyWords * 32)];

    /// <summary>
    /// Sends this frame's input: the keys only while <paramref name="keys"/> (the world has the keyboard), the buttons and
    /// wheel only while <paramref name="buttons"/> (the pointer is over it). <paramref name="pointer"/> is in the target's
    /// pixels.
    /// </summary>
    public static void Send(IGpuBridge bridge, Inputs inputs, Vector2 pointer, bool keys, bool buttons)
    {
        Span<uint> held = bridge.WriteInbox(Keys, KeyWords);
        held.Clear();
        if (keys)
        {
            foreach (ScanCode code in Codes)
            {
                if (inputs.Keyboard.IsDown(code))
                    held[(int)code >> 5] |= 1u << ((int)code & 31);
            }
        }

        Mouse mouse = inputs.Mouse;
        uint down = !buttons ? 0u
            : (mouse.LeftButton.IsDown ? 1u : 0u) | (mouse.RightButton.IsDown ? 2u : 0u) | (mouse.MiddleButton.IsDown ? 4u : 0u);
        bridge.WriteInbox(Pointer, 1)[0] = new PointerRow(pointer, down, buttons ? mouse.Wheel : 0);
    }
}
