using SDL3;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MoonWorks.Input
{
	/// <summary>
	/// Xanadu: X11 input times. SDL stamps an X event when it reads it, so each event's server time is noted as SDL is about to
	/// handle it, with SDL's clock then: SDL's own event is stamped between that and the next.
	/// </summary>
	internal sealed class X11Times : InputTimes
	{
		private const int KeyPress = 2, MotionNotify = 6, GenericEvent = 35;
		private const int XiKeyPress = 2, XiMotion = 6, XiRawMotion = 17;
		// Offsets in XKeyEvent, XButtonEvent and XMotionEvent, then in XGenericEventCookie and XIDeviceEvent or XIRawEvent.
		private const int CoreTime = 56, CookieType = 36, CookieData = 48, XiTime = 40;

		private readonly record struct Handled(ulong SdlTime, long At);

		private readonly SDL.SDL_X11EventHook _hook;
		private readonly List<Handled> _handled = [];
		private int _next;

		public X11Times()
		{
			_hook = Hook;
			SDL.SDL_SetX11EventHook(_hook, IntPtr.Zero);
		}

		private bool Hook(IntPtr userdata, IntPtr xevent)
		{
			if (ServerTime(xevent) is { } milliseconds && FromServer(milliseconds, Stopwatch.GetTimestamp()) is { } at)
			{
				_handled.Add(new Handled(SDL.SDL_GetTicksNS(), at));
			}
			return true;
		}

		private static uint? ServerTime(IntPtr xevent)
		{
			int type = Marshal.ReadInt32(xevent);
			if (type is >= KeyPress and <= MotionNotify)
			{
				return (uint) Marshal.ReadInt64(xevent, CoreTime);
			}
			if (type != GenericEvent || Marshal.ReadInt32(xevent, CookieType) is not (>= XiKeyPress and <= XiMotion or XiRawMotion))
			{
				return null;
			}
			IntPtr data = Marshal.ReadIntPtr(xevent, CookieData);
			return data == IntPtr.Zero ? null : (uint) Marshal.ReadInt64(data, XiTime);
		}

		public override long At(in SDL.SDL_Event evt)
		{
			ulong stamped = evt.common.timestamp;
			while (_next < _handled.Count && _handled[_next].SdlTime <= stamped)
			{
				_next++;
			}
			return _next > 0 && IsDisplayInput(evt) ? _handled[_next - 1].At : FromSdl(stamped);
		}

		private static bool IsDisplayInput(in SDL.SDL_Event evt) => (SDL.SDL_EventType) evt.type is
			SDL.SDL_EventType.SDL_EVENT_KEY_DOWN or SDL.SDL_EventType.SDL_EVENT_KEY_UP or SDL.SDL_EventType.SDL_EVENT_MOUSE_MOTION
			or SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP;

		public override void AfterRead()
		{
			_handled.Clear();
			_next = 0;
		}

		public override void Dispose() => SDL.SDL_SetX11EventHook(null, IntPtr.Zero);
	}
}
