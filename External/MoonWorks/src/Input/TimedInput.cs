using System.Diagnostics;
using System.Numerics;

namespace MoonWorks.Input
{
	/// <summary>Xanadu: which device a <see cref="TimedInput"/> came from.</summary>
	public enum InputDevice { Keyboard, Mouse, Gamepad }

	/// <summary>Xanadu: what a <see cref="TimedInput"/> did. A <see cref="Move"/> is the mouse's alone.</summary>
	public enum InputChange { Down, Up, Move }

	/// <summary>
	/// Xanadu: one thing the player did, when they did it: a key or button going down or up (its scancode, or its index on the
	/// mouse or gamepad), or the mouse moving. <paramref name="At"/> is on <see cref="Stopwatch.GetTimestamp"/>'s clock, the
	/// one the audio's position is on too. <paramref name="Pointer"/> is where the mouse was then, in the window's pixels.
	/// </summary>
	public readonly record struct TimedInput(InputDevice Device, InputChange Change, int Index, long At, Vector2 Pointer);
}
