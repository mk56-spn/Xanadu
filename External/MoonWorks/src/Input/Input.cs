using SDL3;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;

namespace MoonWorks.Input
{
	/// <summary>
	/// The main container class for all input tracking.
	/// Your Game class will automatically have a reference to this class.
	/// </summary>
	public class Inputs
	{
		public const int MAX_GAMEPADS = 4;

		/// <summary>
        /// Button presses older than the discard threshold will be discarded when inputs are processed.
		/// This can be useful if you want to throw away inputs received during long lag spikes.
		/// By default, button presses will never be discarded.
        /// </summary>
		public static TimeSpan ButtonDiscardThreshold = TimeSpan.MaxValue;

		/// <summary>
		/// The reference to the Keyboard input abstraction.
		/// </summary>
		public Keyboard Keyboard { get; }

		/// <summary>
		/// The reference to the Mouse input abstraction.
		/// </summary>
		public Mouse Mouse { get; }

		Gamepad[] Gamepads;
		Dictionary<uint, Gamepad> JoystickIDToGamepad = [];

		public static event Action<char> TextInput;

		/// <summary>
		/// True if any input on any input device is active. Useful for input remapping.
		/// </summary>
		public bool AnyPressed { get; private set; }

		/// <summary>
		/// Contains a reference to an arbitrary VirtualButton that was pressed this frame. Useful for input remapping.
		/// </summary>
		public VirtualButton AnyPressedButton { get; private set; }

		public delegate void OnGamepadConnectedFunc(int slot);

		/// <summary>
		/// Called when a gamepad has been connected.
		/// </summary>
		/// <param name="slot">The slot where the connection occurred.</param>
		public OnGamepadConnectedFunc OnGamepadConnected = delegate { };

		public delegate void OnGamepadDisconnectedFunc(int slot);

		/// <summary>
		/// Called when a gamepad has been disconnected.
		/// </summary>
		/// <param name="slot">The slot where the disconnection occurred.</param>
		public OnGamepadDisconnectedFunc OnGamepadDisconnected = delegate { };

		internal Inputs()
		{
			Keyboard = new Keyboard();
			Mouse = new Mouse();

			Gamepads = new Gamepad[MAX_GAMEPADS];

			// initialize dummy controllers
			for (var slot = 0; slot < MAX_GAMEPADS; slot += 1)
			{
				Gamepads[slot] = new Gamepad(IntPtr.Zero, slot);
			}
		}

		/// <summary>
		/// Xanadu: everything the player did that this update read, oldest first, each when it happened, so one can be judged
		/// then rather than when the frame read it. A held key's repeats are left out.
		/// </summary>
		public IReadOnlyList<TimedInput> Events => events;

		/// <summary>Xanadu: when this update's input was read, on the events' clock: they hold all that was known by then.</summary>
		public long ReadAt { get; private set; } = Stopwatch.GetTimestamp();

		private readonly List<TimedInput> events = [];
		private readonly List<TimedInput> arrived = [];
		private Vector2 pointer;
		private readonly GamepadPump gamepadPump = new();

		/// <summary>Xanadu: an input event SDL gave, and when it happened.</summary>
		internal void Add(in SDL.SDL_Event evt, long at)
		{
			TimedInput? told = (SDL.SDL_EventType) evt.type switch
			{
				SDL.SDL_EventType.SDL_EVENT_KEY_DOWN or SDL.SDL_EventType.SDL_EVENT_KEY_UP when !evt.key.repeat =>
					new TimedInput(InputDevice.Keyboard, Change(evt.key.down), (int) evt.key.scancode, at, default),
				SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP =>
					new TimedInput(InputDevice.Mouse, Change(evt.button.down), evt.button.button - 1, at, default),
				SDL.SDL_EventType.SDL_EVENT_MOUSE_MOTION =>
					new TimedInput(InputDevice.Mouse, InputChange.Move, 0, at, new Vector2(evt.motion.x, evt.motion.y)),
				SDL.SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN or SDL.SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP when GetGamepadFromJoystickID(evt.gbutton.which) != null =>
					new TimedInput(InputDevice.Gamepad, Change(evt.gbutton.down), evt.gbutton.button, at, default),
				_ => null
			};
			if (told is { } input)
			{
				arrived.Add(input);
			}

			static InputChange Change(bool down) => down ? InputChange.Down : InputChange.Up;
		}

		/// <summary>
		/// Puts what arrived in order of time and gives each the pointer's place then. The devices come through different
		/// queues; what shares a time stays in the order it came.
		/// </summary>
		private void Sort()
		{
			events.Clear();
			foreach (var input in arrived.OrderBy(input => input.At))
			{
				if (input.Change == InputChange.Move)
				{
					pointer = input.Pointer;
				}
				events.Add(input with { Pointer = pointer });
			}
			arrived.Clear();
		}

		// Assumes that SDL_PumpEvents has been called!
		internal void Update()
		{
			var timestamp = SDL.SDL_GetTicksNS();
			ReadAt = Stopwatch.GetTimestamp();
			Sort();

			AnyPressed = false;
			AnyPressedButton = default; // DeviceKind.None

			Keyboard.Update(timestamp);

			if (Keyboard.AnyPressed)
			{
				AnyPressed = true;
				AnyPressedButton = Keyboard.AnyPressedButton;
			}

			Mouse.Update(timestamp);

			if (Mouse.AnyPressed)
			{
				AnyPressed = true;
				AnyPressedButton = Mouse.AnyPressedButton;
			}

			foreach (var gamepad in Gamepads)
			{
				gamepad.Update(timestamp);

				if (gamepad.AnyPressed)
				{
					AnyPressed = true;
					AnyPressedButton = gamepad.AnyPressedButton;
				}
			}
		}

		/// <summary>
		/// Returns true if a gamepad is currently connected in the given slot.
		/// </summary>
		/// <param name="slot">Range: 0-3</param>
		/// <returns></returns>
		public bool GamepadExists(int slot)
		{
			if (slot < 0 || slot >= MAX_GAMEPADS)
			{
				return false;
			}

			return !Gamepads[slot].IsDummy;
		}

		/// <summary>
		/// Gets a gamepad associated with the given slot.
		/// The first n slots are guaranteed to occupied with gamepads if they are connected.
		/// If a gamepad does not exist for the given slot, a dummy object with all inputs in default state will be returned.
		/// You can check if a gamepad is connected in a slot with the GamepadExists function.
		/// </summary>
		/// <param name="slot">Range: 0-3</param>
		public Gamepad GetGamepad(int slot)
		{
			return Gamepads[slot];
		}

		internal Gamepad GetGamepadFromJoystickID(uint index)
        {
            if (JoystickIDToGamepad.TryGetValue(index, out var gamepad))
            {
                return gamepad;
            }

			return null;
        }

		internal void AddGamepad(uint index)
		{
			for (var slot = 0; slot < MAX_GAMEPADS; slot += 1)
			{
				if (!GamepadExists(slot))
				{
					var openResult = SDL.SDL_OpenGamepad(index);
					if (openResult == 0)
					{
						Logger.LogError("Error opening gamepad!");
						Logger.LogError(SDL.SDL_GetError());
					}
					else
					{
						Gamepads[slot].Register(openResult);
						Logger.LogInfo($"Gamepad {Gamepads[slot].Name} added to slot {slot}!");

						JoystickIDToGamepad[index] = Gamepads[slot];
						gamepadPump.Run(true);

						if (OnGamepadConnected != null)
						{
							OnGamepadConnected(slot);
						}
					}

					return;
				}
			}

			Logger.LogInfo("Too many gamepads already!");
		}

		internal void RemoveGamepad(uint joystickInstanceID)
		{
			for (int slot = 0; slot < MAX_GAMEPADS; slot += 1)
			{
				if (joystickInstanceID == Gamepads[slot].JoystickInstanceID)
				{
					Logger.LogInfo($"Gamepad {Gamepads[slot].Name} removed from slot {slot}!");
					SDL.SDL_CloseGamepad(Gamepads[slot].Handle);
					Gamepads[slot].Unregister();
					JoystickIDToGamepad.Remove(joystickInstanceID);
					gamepadPump.Run(JoystickIDToGamepad.Count > 0);
					OnGamepadDisconnected(slot);
					return;
				}
			}
		}

		/// <summary>Xanadu: lets go of what reads input beside the frame, before SDL quits.</summary>
		internal void Quit() => gamepadPump.Dispose();

		internal static void OnTextInput(char c)
		{
			if (TextInput != null)
			{
				TextInput(c);
			}
		}

		internal static TimeSpan TimestampDifference(ulong frameTimestamp, ulong eventTimestamp)
        {
            return new TimeSpan((long) (frameTimestamp - eventTimestamp) / 100);
        }
	}
}
