using SDL3;
using System;
using System.Diagnostics;

namespace MoonWorks.Input
{
	/// <summary>
	/// Xanadu: when an SDL event happened, on <see cref="Stopwatch.GetTimestamp"/>'s clock. SDL's own timestamps can't be used
	/// as they are: on Wayland they are the compositor's time moved by an offset SDL guesses from how late it read the first
	/// events, on X11 they are when SDL read the event, and its clock drifts from the monotonic one by milliseconds an hour.
	/// So the display server's time is taken from beside SDL: <see cref="WaylandTimes"/> and <see cref="X11Times"/>. A server
	/// gives whole milliseconds, cut short, so its event is put in the middle of the one it names.
	/// </summary>
	internal class InputTimes : IDisposable
	{
		/// <summary>The most an event may have waited: a server's time further back than this isn't on the monotonic clock.</summary>
		private const uint LongestWaitMs = 600_000;

		private static readonly long TicksPerMs = Stopwatch.Frequency / 1000;

		/// <summary>The times of the video driver in use, which has made <paramref name="window"/>.</summary>
		public static InputTimes Of(Window window) => SDL.SDL_GetCurrentVideoDriver() switch
		{
			"wayland" => WaylandTimes.Create(window) ?? new InputTimes(),
			"x11" => new X11Times(),
			_ => new InputTimes()
		};

		public virtual void BeforePump() { }

		/// <summary>SDL has pumped, and its events are about to be read.</summary>
		public virtual void AfterPump() { }

		/// <summary>When <paramref name="evt"/> happened. Events are asked for in the order SDL gives them.</summary>
		public virtual long At(in SDL.SDL_Event evt) => FromSdl(evt.common.timestamp);

		/// <summary>The pump's events are all read.</summary>
		public virtual void AfterRead() { }

		public virtual void Dispose() { }

		/// <summary>SDL's nanoseconds on the monotonic clock, never later than now.</summary>
		protected static long FromSdl(ulong timestamp)
		{
			long now = Stopwatch.GetTimestamp();
			ulong sdlNow = SDL.SDL_GetTicksNS();
			ulong ago = sdlNow > timestamp ? sdlNow - timestamp : 0;
			return now - (long) (ago * (double) Stopwatch.Frequency / 1e9);
		}

		/// <summary>
		/// The low 32 bits of a server's monotonic milliseconds as a time at or before <paramref name="now"/>, or null when they
		/// can't be: a server may count from anywhere it likes, though every one in use counts as the kernel does.
		/// </summary>
		internal static long? FromServer(uint milliseconds, long now)
		{
			long nowMs = now / TicksPerMs;
			uint ago = (uint) nowMs - milliseconds;
			if (ago > LongestWaitMs)
			{
				return null;
			}
			return System.Math.Min((nowMs - ago) * TicksPerMs + TicksPerMs / 2, now);
		}
	}
}
