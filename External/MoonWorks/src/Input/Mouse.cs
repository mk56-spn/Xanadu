using System.Collections.Generic;
using System.Numerics;
using SDL3;

namespace MoonWorks.Input
{
	/// <summary>
	/// The mouse input device abstraction.
	/// </summary>
	public class Mouse
	{
		public MouseButton LeftButton { get; }
		public MouseButton MiddleButton { get; }
		public MouseButton RightButton { get; }
		public MouseButton X1Button { get; }
		public MouseButton X2Button { get; }

		/// <summary>Xanadu: where the pointer is in the window, with the part of a pixel <see cref="X"/> and <see cref="Y"/> leave out.</summary>
		public Vector2 Position { get; private set; }

		/// <summary>Xanadu: the window's pixels to the pixels a game is laid out in, which the game keeps.</summary>
		public Vector2 Scale { get; set; } = Vector2.One;

		public int X { get; private set; }
		public int Y { get; private set; }
		public int DeltaX { get; private set; }
		public int DeltaY { get; private set; }

		// note that this is a delta value
		public int Wheel { get; private set; }
		internal int WheelRaw;
		private int previousWheelRaw = 0;

		/// <summary>
		/// True if any button on the keyboard is active. Useful for input remapping.
		/// </summary>
		public bool AnyPressed { get; private set; }

		/// <summary>
		/// Contains a reference to an arbitrary MouseButton that was pressed this frame. Useful for input remapping.
		/// </summary>
		public MouseButton AnyPressedButton { get; private set; }

		public bool Visible => SDL.SDL_CursorVisible();

		private readonly MouseButton[] CodeToButton;
		private readonly List<SDL.SDL_MouseButtonEvent>[] ButtonEvents = [];

		internal Mouse()
		{
			LeftButton = new MouseButton(this, MouseButtonCode.Left, 1);
			MiddleButton = new MouseButton(this, MouseButtonCode.Middle, 2);
			RightButton = new MouseButton(this, MouseButtonCode.Right, 3);
			X1Button = new MouseButton(this, MouseButtonCode.X1, 4);
			X2Button = new MouseButton(this, MouseButtonCode.X2, 5);

			CodeToButton =
			[
				LeftButton,
				RightButton,
				MiddleButton,
				X1Button,
				X2Button
			];
			ButtonEvents = new List<SDL.SDL_MouseButtonEvent>[CodeToButton.Length];

			for (var i = 0; i < CodeToButton.Length; i += 1)
            {
                ButtonEvents[i] = [];
            }
		}

		/// <summary>Xanadu: where <see cref="GivenInput"/> put the pointer, until a hand moves the mouse.</summary>
		private Vector2? given;

		internal void Moved(in SDL.SDL_Event evt) =>
			given = GivenInput.Is(evt) ? new Vector2(evt.motion.x, evt.motion.y) : null;

		internal void AddButtonEvent(SDL.SDL_MouseButtonEvent evt)
        {
			ButtonEvents[evt.button - 1].Add(evt);
        }

		private static bool ButtonWasPressed(ulong frameTimestamp, List<SDL.SDL_MouseButtonEvent> events)
        {
			foreach (var buttonEvent in events)
			{
				if (buttonEvent.down && Inputs.TimestampDifference(frameTimestamp, buttonEvent.timestamp) < Inputs.ButtonDiscardThreshold)
				{
					return true;
				}
			}
			return false;
        }

		internal void Update(ulong timestamp)
		{
			AnyPressed = false;
			_ = SDL.SDL_GetMouseState(out var x, out var y);
			_ = SDL.SDL_GetRelativeMouseState(out var deltaX, out var deltaY);

			if (given is { } place)
			{
				(deltaX, deltaY) = (place.X - Position.X, place.Y - Position.Y);
				(x, y) = (place.X, place.Y);
			}

			Position = new Vector2(x, y);
			X = (int) x;
			Y = (int) y;
			DeltaX = (int) deltaX;
			DeltaY = (int) deltaY;

			Wheel = WheelRaw - previousWheelRaw;
			previousWheelRaw = WheelRaw;

			foreach (var button in CodeToButton)
            {
                var events = ButtonEvents[button.Index - 1];

				bool isDown = button.Down;
				bool wasPressed = isDown;

				if (events.Count > 0)
                {
                    wasPressed = ButtonWasPressed(timestamp, events);
					isDown = events[^1].down;
					events.Clear();
                }

				button.Update(wasPressed, isDown);

				if (button.IsPressed)
				{
					AnyPressed = true;
					AnyPressedButton = button;
				}

            }
		}

		/// <summary>
		/// Gets a button from the mouse given a MouseButtonCode.
		/// </summary>
		public MouseButton Button(MouseButtonCode buttonCode)
		{
			return CodeToButton[(int) buttonCode];
		}

		/// <summary>
		/// Gets a button state from a mouse button corresponding to the given MouseButtonCode.
		/// </summary>
		public ButtonState ButtonState(MouseButtonCode buttonCode)
		{
			return CodeToButton[(int) buttonCode].State;
		}

		public void Show()
		{
			SDL.SDL_ShowCursor();
		}

		public void Hide()
		{
			SDL.SDL_HideCursor();
		}

		public void SetRelativeMode(Window window, bool enabled) => SDL.SDL_SetWindowRelativeMouseMode(window.Handle, enabled);
		public bool IsRelative(Window window) => SDL.SDL_GetWindowRelativeMouseMode(window.Handle);
	}
}
