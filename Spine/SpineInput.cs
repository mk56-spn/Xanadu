using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MoonWorks.Input;
using Xanadu.GpuBridge;

namespace Xanadu.Spine;

/// <summary>
/// What the player does this frame, sent to a world's <c>engine.input</c> inboxes. Only the raw state is sent: a bit for
/// every key held (by SDL scancode, as MoonWorks numbers <see cref="ScanCode"/>), the pointer on the world's target
/// with its buttons held and the wheel, and a row for every pad plugged in. The GPU works out what was pressed or let go (<c>input_ingest</c>). A plan
/// without <c>engine.input</c> ignores both. A frame's input is a value (<see cref="SpineInputFrame"/>), so it can be
/// kept and sent again: a replay (Docs/xslang/spine.md §12.2).
/// </summary>
public static class SpineInput
{
    /// <summary>Words of held-key bits: 256 scancodes, as <c>InputKeyWords</c> in <c>engine.input</c>.</summary>
    private const int KeyWords = 8;


    private static readonly InboxId<uint> Keys = new("inputKeys");
    private static readonly InboxId<SpinePointerRow> Pointer = new("inputPointer");
    private static readonly InboxId<SpineGamepadRow> Gamepads = new("inputGamepads");
    private static readonly InboxId<SpinePressRow> Presses = new("inputPresses");
    private static readonly InboxId<uint> Text = new("typedText");
    private static readonly InboxId<SpineMusicRow> Music = new("musicNow");
    private static readonly GamepadButtonCode[] PadButtons = [.. Enum.GetValues<GamepadButtonCode>().Where(c => c >= 0)];
    private static readonly ScanCode[] Codes = [.. Enum.GetValues<ScanCode>().Where(c => c > ScanCode.Unknown && (int)c < KeyWords * 32)];

    /// <summary>
    /// This frame's input: the keys and pads only while <paramref name="keys"/> (the world has the keyboard), the buttons and
    /// wheel only while <paramref name="buttons"/> (the pointer is over it). <paramref name="pointer"/> is in the target's
    /// pixels.
    /// </summary>
    public static SpineInputFrame Read(Inputs inputs, Vector2 pointer, bool keys, bool buttons)
    {
        uint[] held = new uint[KeyWords];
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
        return new SpineInputFrame(held, new SpinePointerRow(pointer, down, buttons ? mouse.Wheel : 0), keys ? Pads(inputs) : [],
            [.. inputs.Presses.Where(p => p.Device == PressDevice.Mouse ? buttons && p.Index < 3 : keys).TakeLast(SpinePressRow.Most).Select(SpinePressRow.Of)], default, []);
    }

    /// <summary>Sends <paramref name="frame"/> to the world's input inboxes for the coming frame.</summary>
    public static void Send(IGpuBridge bridge, SpineInputFrame frame)
    {
        frame.Keys.AsSpan().CopyTo(bridge.WriteInbox(Keys, KeyWords));
        bridge.WriteInbox(Pointer, 1)[0] = frame.Pointer;
        frame.Pads.AsSpan().CopyTo(bridge.WriteInbox(Gamepads, frame.Pads.Length));
        frame.Presses.AsSpan().CopyTo(bridge.WriteInbox(Presses, frame.Presses.Length));
        frame.Text.AsSpan().CopyTo(bridge.WriteInbox(Text, frame.Text.Length));
        bridge.WriteInbox(Music, 1)[0] = frame.Music;
    }

    /// <summary>Reads and sends this frame's input at once.</summary>
    public static void Send(IGpuBridge bridge, Inputs inputs, Vector2 pointer, bool keys, bool buttons) =>
        Send(bridge, Read(inputs, pointer, keys, buttons));

    private static SpineGamepadRow[] Pads(Inputs inputs)
    {
        var rows = new List<SpineGamepadRow>();
        for (int slot = 0; slot < Inputs.MAX_GAMEPADS; slot++)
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
            rows.Add(new SpineGamepadRow(sticks, triggers, held, (uint)slot));
        }
        return [.. rows];
    }
}

/// <summary>The pointer row, as <c>InputPointer</c> in <c>engine.input</c>: where on the target, buttons held, wheel.</summary>
public readonly record struct SpinePointerRow(Vector2 At, uint Held, int Wheel);

/// <summary>A pad row, as <c>InputGamepad</c> in <c>engine.input</c>: sticks, triggers, a bit a button held, its slot.</summary>
public readonly record struct SpineGamepadRow(Vector4 Sticks, Vector2 Triggers, uint Held, uint Slot);

/// <summary>
/// A press row, as <c>InputPress</c> in <c>engine.input</c>: what went down (a key's scancode, <see cref="Pointer"/> + 0 left,
/// 1 middle, 2 right, or <see cref="Pad"/> + a pad button's code) and how many seconds before the frame's input was read.
/// </summary>
public readonly record struct SpinePressRow(uint Code, float Ago)
{
    /// <summary>The most a frame sends: the inbox's size.</summary>
    internal const int Most = 64;

    public const uint Pointer = 512, Pad = 1024;

    internal static SpinePressRow Of(TimedPress press) => new((uint)press.Index + press.Device switch
    {
        PressDevice.Mouse => Pointer,
        PressDevice.Gamepad => Pad,
        _ => 0u,
    }, press.NanosecondsSince / 1e9f);
}

/// <summary>
/// Where the music is, as <c>MusicNow</c> in <c>engine.sound</c>: the seconds into the track being heard, whether it plays
/// (0 or 1), and the last music command the host has done.
/// </summary>
public readonly record struct SpineMusicRow(float Seconds, uint Playing, uint Seq);

/// <summary>
/// One frame of what a world is told of the outside: held-key bits, the pointer, the pads and each press with its time
/// (<c>engine.input</c>), where the music is (<c>engine.sound</c>), and the characters typed (<c>engine.typing</c>).
/// </summary>
public sealed record SpineInputFrame(uint[] Keys, SpinePointerRow Pointer, SpineGamepadRow[] Pads, SpinePressRow[] Presses, SpineMusicRow Music, uint[] Text);
