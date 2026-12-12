using System.Linq;
using System.Numerics;
using MoonWorks.Input;
using Xanadu.GpuBridge;

namespace Xanadu.Spine;

/// <summary>
/// What the player does this frame, sent to a world's <c>engine.input</c> inboxes. Only the raw state is sent: a bit for
/// every key held (by SDL scancode, as MoonWorks numbers <see cref="ScanCode"/>), the pointer on the world's target
/// with its buttons held and the wheel, and a row for every pad plugged in. The GPU works out what was pressed or let go (<c>input_ingest</c>). A plan
/// without <c>engine.input</c> ignores both.
/// </summary>
public static class SpineInput
{
    /// <summary>Words of held-key bits: 256 scancodes, as <c>InputKeyWords</c> in <c>engine.input</c>.</summary>
    private const int KeyWords = 8;

    /// <summary>The pointer row, as <c>InputPointer</c> in <c>engine.input</c>: where on the target, buttons held, wheel.</summary>
    private readonly record struct PointerRow(Vector2 At, uint Held, int Wheel);

    /// <summary>A pad row, as <c>InputGamepad</c> in <c>engine.input</c>: sticks, triggers, a bit a button held, its slot.</summary>
    private readonly record struct GamepadRow(Vector4 Sticks, Vector2 Triggers, uint Held, uint Slot);

    private static readonly InboxId<uint> Keys = new("inputKeys");
    private static readonly InboxId<PointerRow> Pointer = new("inputPointer");
    private static readonly InboxId<GamepadRow> Gamepads = new("inputGamepads");
    private static readonly GamepadButtonCode[] PadButtons = [.. Enum.GetValues<GamepadButtonCode>().Where(c => c >= 0)];
    private static readonly ScanCode[] Codes = [.. Enum.GetValues<ScanCode>().Where(c => c > ScanCode.Unknown && (int)c < KeyWords * 32)];

    /// <summary>
    /// Sends this frame's input: the keys and pads only while <paramref name="keys"/> (the world has the keyboard), the buttons and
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
        SendGamepads(bridge, inputs, keys);
    }

    private static void SendGamepads(IGpuBridge bridge, Inputs inputs, bool keys)
    {
        int plugged = 0;
        for (int slot = 0; keys && slot < Inputs.MAX_GAMEPADS; slot++)
            plugged += inputs.GamepadExists(slot) ? 1 : 0;
        Span<GamepadRow> rows = bridge.WriteInbox(Gamepads, plugged);
        int at = 0;
        for (int slot = 0; at < plugged && slot < Inputs.MAX_GAMEPADS; slot++)
        {
            if (!inputs.GamepadExists(slot))
                continue;
            Gamepad pad = inputs.GetGamepad(slot);
            uint held = 0;
            foreach (GamepadButtonCode code in PadButtons)
            {
                if (pad.Button(code).IsDown)
                    held |= 1u << (int)code;
            }
            var sticks = new Vector4(pad.AxisValue(AxisCode.LeftX), pad.AxisValue(AxisCode.LeftY),
                pad.AxisValue(AxisCode.RightX), pad.AxisValue(AxisCode.RightY));
            var triggers = new Vector2(pad.TriggerValue(TriggerCode.Left), pad.TriggerValue(TriggerCode.Right));
            rows[at++] = new GamepadRow(sticks, triggers, held, (uint)slot);
        }
    }
}
