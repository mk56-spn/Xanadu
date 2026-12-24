using SDL3;
using System;
using System.Threading;

namespace MoonWorks.Input
{
	/// <summary>
	/// Xanadu: reads the gamepads off the frame, once a millisecond while one is plugged in. Many pads are only stamped when SDL
	/// reads them, and the rest by a clock whose offset it guesses, so a frame's length would show in both. An event read
	/// here happened after the reading before began: a stamp from before that is moved up to it.
	/// </summary>
	internal sealed unsafe class GamepadPump : IDisposable
	{
		private const int SleepMs = 1;

		private readonly SDL.SDL_EventFilter _watch;
		private Thread _thread;
		private volatile bool _runs;
		private ulong _lastRead;

		public GamepadPump()
		{
			_watch = Stamp;
			SDL.SDL_AddEventWatch(_watch, IntPtr.Zero);
		}

		/// <summary>Reads them while <paramref name="plugged"/>, and not otherwise.</summary>
		public void Run(bool plugged)
		{
			if (plugged == _runs)
			{
				return;
			}
			_runs = plugged;
			if (!plugged)
			{
				_thread.Join();
				return;
			}
			_lastRead = SDL.SDL_GetTicksNS();
			_thread = new Thread(Loop) { IsBackground = true, Name = "gamepads", Priority = ThreadPriority.AboveNormal };
			_thread.Start();
		}

		private void Loop()
		{
			while (_runs)
			{
				ulong began = SDL.SDL_GetTicksNS();
				SDL.SDL_UpdateGamepads();
				Volatile.Write(ref _lastRead, began);
				Thread.Sleep(SleepMs);
			}
		}

		/// <summary>SDL shows an event here before it queues it, on the thread that read it.</summary>
		private bool Stamp(IntPtr userdata, SDL.SDL_Event* evt)
		{
			if ((SDL.SDL_EventType) evt->type is SDL.SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN or SDL.SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP
				or SDL.SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION && _runs)
			{
				evt->common.timestamp = System.Math.Max(evt->common.timestamp, Volatile.Read(ref _lastRead));
			}
			return true;
		}

		public void Dispose()
		{
			Run(false);
			SDL.SDL_RemoveEventWatch(_watch, IntPtr.Zero);
		}
	}
}
