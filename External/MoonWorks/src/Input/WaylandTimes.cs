using SDL3;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MoonWorks.Input
{
	/// <summary>
	/// Xanadu: Wayland input times. SDL only gives a time moved by an offset it guesses, so the compositor is asked for the same
	/// keys and mouse a second time, on SDL's own connection but in a queue of ours, and each SDL event takes the time of its
	/// twin.
	/// </summary>
	internal sealed unsafe class WaylandTimes : InputTimes
	{
		private const uint DisplayGetRegistry = 1, RegistryBind = 0, SeatGetPointer = 0, SeatGetKeyboard = 1;
		private const uint SeatHasPointer = 1, SeatHasKeyboard = 2;

		/// <summary>Version 1 of a seat: its pointer and keyboard send nothing but the events listed below.</summary>
		private const uint SeatVersion = 1;

		/// <summary>The most to wait for a twin that isn't there yet. SDL's own events have none, and are few.</summary>
		private const int TwinWaitMs = 1;

		private readonly record struct Twin(InputDevice Device, InputChange Change, ulong What, uint Milliseconds);

		private sealed class Seat { public IntPtr Pointer, Keyboard; }

		/// <summary>There is one connection, SDL's, and callbacks from C find it here.</summary>
		private static WaylandTimes _current;

		private readonly IntPtr _display, _queue, _seatInterface, _pointerInterface, _keyboardInterface;
		private readonly Dictionary<IntPtr, Seat> _seats = [];
		private readonly List<Twin> _twins = [];

		/// <summary>How many of the twins, the first ones, were left over by the pump before.</summary>
		private int _left;
		private readonly IntPtr* _registryEvents, _seatEvents, _pointerEvents, _keyboardEvents;

		/// <summary>The times of <paramref name="window"/>'s connection, or null when it can't be listened to.</summary>
		public static WaylandTimes Create(Window window)
		{
			IntPtr display = SDL.SDL_GetPointerProperty(SDL.SDL_GetWindowProperties(window.Handle), SDL.SDL_PROP_WINDOW_WAYLAND_DISPLAY_POINTER, IntPtr.Zero);
			return display != IntPtr.Zero && NativeLibrary.TryLoad(Wl.Library, out IntPtr library) ? new WaylandTimes(display, library) : null;
		}

		private WaylandTimes(IntPtr display, IntPtr library)
		{
			_current = this;
			_display = display;
			_seatInterface = NativeLibrary.GetExport(library, "wl_seat_interface");
			_pointerInterface = NativeLibrary.GetExport(library, "wl_pointer_interface");
			_keyboardInterface = NativeLibrary.GetExport(library, "wl_keyboard_interface");

			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, IntPtr, uint, void> global = &OnGlobal;
			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, void> globalRemoved = &OnGlobalRemoved, capabilities = &OnCapabilities;
			_registryEvents = Table((IntPtr) global, (IntPtr) globalRemoved);
			_seatEvents = Table((IntPtr) capabilities);

			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, IntPtr, int, int, void> pointerEnter = &OnPointerEnter;
			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, IntPtr, void> leave = &OnLeave;
			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, int, int, void> motion = &OnMotion;
			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, uint, uint, uint, void> button = &OnButton, key = &OnKey;
			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, uint, int, void> axis = &OnAxis;
			_pointerEvents = Table((IntPtr) pointerEnter, (IntPtr) leave, (IntPtr) motion, (IntPtr) button, (IntPtr) axis);

			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, int, uint, void> keymap = &OnKeymap;
			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, IntPtr, IntPtr, void> keyboardEnter = &OnKeyboardEnter;
			delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, uint, uint, uint, uint, void> modifiers = &OnModifiers;
			_keyboardEvents = Table((IntPtr) keymap, (IntPtr) keyboardEnter, (IntPtr) leave, (IntPtr) key, (IntPtr) modifiers);

			_queue = Wl.wl_display_create_queue(display);
			IntPtr ours = Wl.wl_proxy_create_wrapper(display);
			Wl.wl_proxy_set_queue(ours, _queue);
			Wl.Argument* made = stackalloc Wl.Argument[1];
			made[0] = default;
			IntPtr registry = Wl.wl_proxy_marshal_array_constructor(ours, DisplayGetRegistry, made, NativeLibrary.GetExport(library, "wl_registry_interface"));
			Wl.wl_proxy_wrapper_destroy(ours);
			_ = Wl.wl_proxy_add_listener(registry, _registryEvents, IntPtr.Zero);
			_ = Wl.wl_display_roundtrip_queue(display, _queue); // the seats
			_ = Wl.wl_display_roundtrip_queue(display, _queue); // what each has
		}

		/// <summary>C reads the table for as long as the proxy lives, which is as long as the program.</summary>
		private static IntPtr* Table(params ReadOnlySpan<IntPtr> events)
		{
			IntPtr* table = (IntPtr*) NativeMemory.Alloc((nuint) (events.Length * sizeof(IntPtr)));
			events.CopyTo(new Span<IntPtr>(table, events.Length));
			return table;
		}

		/// <summary>
		/// Reads all that has come, for SDL's queue and ours. SDL reads once a pump, through a small buffer that a mouse fills in
		/// a stalled frame: the rest would wait a frame more, and an event could be cut off from its twin.
		/// </summary>
		public override void BeforePump() => Drain(0);

		private void Drain(int waitMs)
		{
			var waiting = new Wl.PollFile { File = Wl.wl_display_get_fd(_display), Events = Wl.PollIn };
			while (true)
			{
				while (Wl.wl_display_prepare_read_queue(_display, _queue) != 0)
				{
					if (Wl.wl_display_dispatch_queue_pending(_display, _queue) < 0)
					{
						return;
					}
				}
				if (Wl.poll(&waiting, 1, waitMs) <= 0)
				{
					Wl.wl_display_cancel_read(_display);
					return;
				}
				if (Wl.wl_display_read_events(_display) != 0)
				{
					return;
				}
				waitMs = 0;
			}
		}

		public override void AfterPump() => _ = Wl.wl_display_dispatch_queue_pending(_display, _queue);

		public override long At(in SDL.SDL_Event evt)
		{
			(InputDevice device, InputChange change, ulong what) = Told(evt);
			int twin = Find();
			if (twin < 0 && device != InputDevice.Gamepad)
			{
				// The two are sent one after the other, and now and then SDL has read the first before the second is there.
				Drain(TwinWaitMs);
				AfterPump();
				twin = Find();
			}
			if (twin < 0)
			{
				// SDL's own doing, like the keys it lets go when the window loses the keyboard: stamped as it does it.
				return FromSdl(evt.common.timestamp);
			}
			uint milliseconds = _twins[twin].Milliseconds;
			// SDL drops some, a move to where the pointer is already; none before this one is asked for again.
			_twins.RemoveRange(0, twin + 1);
			_left = System.Math.Max(0, _left - twin - 1);
			return FromServer(milliseconds, Stopwatch.GetTimestamp()) ?? FromSdl(evt.common.timestamp);

			int Find() => _twins.FindIndex(t => t.What == what && t.Change == change && t.Device == device);
		}

		/// <summary>A twin may come a pump before its event, never more: one left twice is of an event SDL dropped.</summary>
		public override void AfterRead()
		{
			_twins.RemoveRange(0, _left);
			_left = _twins.Count;
		}

		public override void Dispose() => _current = null;

		/// <summary>What the compositor said for SDL to give <paramref name="evt"/>: a key's code, a button's, or a place.</summary>
		private static (InputDevice, InputChange, ulong) Told(in SDL.SDL_Event evt) => (SDL.SDL_EventType) evt.type switch
		{
			SDL.SDL_EventType.SDL_EVENT_KEY_DOWN => (InputDevice.Keyboard, InputChange.Down, evt.key.raw),
			SDL.SDL_EventType.SDL_EVENT_KEY_UP => (InputDevice.Keyboard, InputChange.Up, evt.key.raw),
			SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN => (InputDevice.Mouse, InputChange.Down, evt.button.button),
			SDL.SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP => (InputDevice.Mouse, InputChange.Up, evt.button.button),
			SDL.SDL_EventType.SDL_EVENT_MOUSE_MOTION => (InputDevice.Mouse, InputChange.Move, Place((int) MathF.Round(evt.motion.x * 256), (int) MathF.Round(evt.motion.y * 256))),
			_ => (InputDevice.Gamepad, InputChange.Down, ulong.MaxValue)
		};

		private static ulong Place(int x, int y) => (ulong) (uint) x << 32 | (uint) y;

		/// <summary>SDL's number for a button the kernel numbers from BTN_LEFT: left, right, middle, side, extra.</summary>
		private static ulong SdlButton(uint button) => (button - 0x110) switch { 0 => 1, 1 => 3, 2 => 2, 3 => 4, 4 => 5, var other => other + 1 };

		private static void Heard(InputDevice device, InputChange change, ulong what, uint milliseconds) =>
			_current?._twins.Add(new Twin(device, change, what, milliseconds));

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnGlobal(IntPtr data, IntPtr registry, uint name, IntPtr kind, uint version)
		{
			if (_current is not { } times || Marshal.PtrToStringUTF8(kind) != "wl_seat")
			{
				return;
			}
			Wl.Argument* bind = stackalloc Wl.Argument[4];
			(bind[0].Number, bind[1].Pointer, bind[2].Number, bind[3].Pointer) = (name, kind, SeatVersion, IntPtr.Zero);
			IntPtr seat = Wl.wl_proxy_marshal_array_constructor_versioned(registry, RegistryBind, bind, times._seatInterface, SeatVersion);
			times._seats[seat] = new Seat();
			_ = Wl.wl_proxy_add_listener(seat, times._seatEvents, IntPtr.Zero);
		}

		/// <summary>A seat's keyboard or mouse was plugged in or out: what we ask of it lives as long as the seat has one.</summary>
		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnCapabilities(IntPtr data, IntPtr seat, uint capabilities)
		{
			if (_current is not { } times || !times._seats.TryGetValue(seat, out Seat has))
			{
				return;
			}
			has.Pointer = times.Follow(seat, has.Pointer, (capabilities & SeatHasPointer) != 0, SeatGetPointer, times._pointerInterface, times._pointerEvents);
			has.Keyboard = times.Follow(seat, has.Keyboard, (capabilities & SeatHasKeyboard) != 0, SeatGetKeyboard, times._keyboardInterface, times._keyboardEvents);
		}

		private IntPtr Follow(IntPtr seat, IntPtr device, bool wanted, uint get, IntPtr kind, IntPtr* events)
		{
			if (wanted == (device != IntPtr.Zero))
			{
				return device;
			}
			if (!wanted)
			{
				Wl.wl_proxy_destroy(device);
				return IntPtr.Zero;
			}
			Wl.Argument* made = stackalloc Wl.Argument[1];
			made[0] = default;
			device = Wl.wl_proxy_marshal_array_constructor(seat, get, made, kind);
			_ = Wl.wl_proxy_add_listener(device, events, IntPtr.Zero);
			return device;
		}

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnMotion(IntPtr data, IntPtr pointer, uint milliseconds, int x, int y) =>
			Heard(InputDevice.Mouse, InputChange.Move, Place(x, y), milliseconds);

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnButton(IntPtr data, IntPtr pointer, uint serial, uint milliseconds, uint button, uint down) =>
			Heard(InputDevice.Mouse, down != 0 ? InputChange.Down : InputChange.Up, SdlButton(button), milliseconds);

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnKey(IntPtr data, IntPtr keyboard, uint serial, uint milliseconds, uint key, uint down) =>
			Heard(InputDevice.Keyboard, down != 0 ? InputChange.Down : InputChange.Up, key, milliseconds);

		/// <summary>The keymap comes as a file of ours to close; SDL has read its own.</summary>
		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnKeymap(IntPtr data, IntPtr keyboard, uint format, int file, uint size) => _ = Wl.close(file);

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnGlobalRemoved(IntPtr data, IntPtr registry, uint name) { }

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnPointerEnter(IntPtr data, IntPtr pointer, uint serial, IntPtr surface, int x, int y) { }

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnKeyboardEnter(IntPtr data, IntPtr keyboard, uint serial, IntPtr surface, IntPtr keys) { }

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnLeave(IntPtr data, IntPtr device, uint serial, IntPtr surface) { }

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnAxis(IntPtr data, IntPtr pointer, uint milliseconds, uint axis, int value) { }

		[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
		private static void OnModifiers(IntPtr data, IntPtr keyboard, uint serial, uint pressed, uint latched, uint locked, uint group) { }
	}

	/// <summary>Xanadu: the parts of libwayland-client <see cref="WaylandTimes"/> uses. SDL has loaded the same library.</summary>
	internal static unsafe partial class Wl
	{
		public const string Library = "libwayland-client.so.0";

		/// <summary>wl_argument: one value of a request.</summary>
		[StructLayout(LayoutKind.Explicit, Size = 8)]
		public struct Argument
		{
			[FieldOffset(0)] public uint Number;
			[FieldOffset(0)] public IntPtr Pointer;
		}

		[LibraryImport(Library)] public static partial IntPtr wl_display_create_queue(IntPtr display);
		[LibraryImport(Library)] public static partial int wl_display_roundtrip_queue(IntPtr display, IntPtr queue);
		[LibraryImport(Library)] public static partial int wl_display_dispatch_queue_pending(IntPtr display, IntPtr queue);
		[LibraryImport(Library)] public static partial int wl_display_prepare_read_queue(IntPtr display, IntPtr queue);
		[LibraryImport(Library)] public static partial int wl_display_read_events(IntPtr display);
		[LibraryImport(Library)] public static partial void wl_display_cancel_read(IntPtr display);
		[LibraryImport(Library)] public static partial int wl_display_get_fd(IntPtr display);
		[LibraryImport(Library)] public static partial IntPtr wl_proxy_create_wrapper(IntPtr proxy);
		[LibraryImport(Library)] public static partial void wl_proxy_wrapper_destroy(IntPtr wrapper);
		[LibraryImport(Library)] public static partial void wl_proxy_set_queue(IntPtr proxy, IntPtr queue);
		[LibraryImport(Library)] public static partial void wl_proxy_destroy(IntPtr proxy);
		[LibraryImport(Library)] public static partial int wl_proxy_add_listener(IntPtr proxy, IntPtr* events, IntPtr data);
		[LibraryImport(Library)] public static partial IntPtr wl_proxy_marshal_array_constructor(IntPtr proxy, uint opcode, Argument* args, IntPtr made);
		[LibraryImport(Library)] public static partial IntPtr wl_proxy_marshal_array_constructor_versioned(IntPtr proxy, uint opcode, Argument* args, IntPtr made, uint version);
		[LibraryImport("libc")] public static partial int close(int file);

		public const short PollIn = 1;

		[StructLayout(LayoutKind.Sequential)]
		public struct PollFile { public int File; public short Events, Found; }

		[LibraryImport("libc")] public static partial int poll(PollFile* files, nuint count, int timeoutMs);
	}
}
