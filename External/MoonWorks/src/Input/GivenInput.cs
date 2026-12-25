using System;
using System.Numerics;
using SDL3;

namespace MoonWorks.Input
{
	/// <summary>
	/// Xanadu: input a program gives in the player's place. It goes on SDL's own event queue, so it is read, timed and
	/// handed out by the code a hand's is; only <see cref="Id"/> tells the two apart, because no display server has a time
	/// for it and SDL's idea of where the mouse is doesn't move with it (<see cref="Mouse.Moved"/>).
	/// </summary>
	public static class GivenInput
	{
		/// <summary>The device these events say they come from; SDL numbers real ones from 1.</summary>
		internal const uint Id = 0x58414E44;

		public static void Move(Window window, Vector2 at)
		{
			var evt = new SDL.SDL_Event();
			evt.motion = new SDL.SDL_MouseMotionEvent
			{
				type = SDL.SDL_EventType.SDL_EVENT_MOUSE_MOTION, timestamp = SDL.SDL_GetTicksNS(), windowID = SDL.SDL_GetWindowID(window.Handle), which = Id, x = at.X, y = at.Y
			};
			Push(ref evt);
		}

		public static void Button(Window window, MouseButtonCode button, bool down, Vector2 at)
		{
			var evt = new SDL.SDL_Event();
			evt.button = new SDL.SDL_MouseButtonEvent
			{
				type = down ? SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN : SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP,
				timestamp = SDL.SDL_GetTicksNS(), windowID = SDL.SDL_GetWindowID(window.Handle), which = Id, down = down, clicks = 1, x = at.X, y = at.Y,
				button = button switch { MouseButtonCode.Left => 1, MouseButtonCode.Middle => 2, MouseButtonCode.Right => 3, MouseButtonCode.X1 => 4, _ => 5 }
			};
			Push(ref evt);
		}

		public static void Wheel(Window window, int notches, Vector2 at)
		{
			var evt = new SDL.SDL_Event();
			evt.wheel = new SDL.SDL_MouseWheelEvent
			{
				type = SDL.SDL_EventType.SDL_EVENT_MOUSE_WHEEL, timestamp = SDL.SDL_GetTicksNS(), windowID = SDL.SDL_GetWindowID(window.Handle), which = Id,
				y = notches, mouse_x = at.X, mouse_y = at.Y
			};
			Push(ref evt);
		}

		public static void Key(Window window, ScanCode key, bool down)
		{
			var evt = new SDL.SDL_Event();
			evt.key = new SDL.SDL_KeyboardEvent
			{
				type = down ? SDL.SDL_EventType.SDL_EVENT_KEY_DOWN : SDL.SDL_EventType.SDL_EVENT_KEY_UP,
				timestamp = SDL.SDL_GetTicksNS(), windowID = SDL.SDL_GetWindowID(window.Handle), which = Id, down = down, scancode = (SDL.SDL_Scancode) key,
				key = SDL.SDL_GetKeyFromScancode((SDL.SDL_Scancode) key, SDL.SDL_Keymod.SDL_KMOD_NONE, false)
			};
			Push(ref evt);
		}

		internal static bool Is(in SDL.SDL_Event evt) => (SDL.SDL_EventType) evt.type switch
		{
			SDL.SDL_EventType.SDL_EVENT_MOUSE_MOTION => evt.motion.which == Id,
			SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP => evt.button.which == Id,
			SDL.SDL_EventType.SDL_EVENT_MOUSE_WHEEL => evt.wheel.which == Id,
			SDL.SDL_EventType.SDL_EVENT_KEY_DOWN or SDL.SDL_EventType.SDL_EVENT_KEY_UP => evt.key.which == Id,
			_ => false
		};

		private static void Push(ref SDL.SDL_Event evt)
		{
			if (!SDL.SDL_PushEvent(ref evt))
			{
				throw new InvalidOperationException($"SDL_PushEvent: {SDL.SDL_GetError()}");
			}
		}
	}
}
