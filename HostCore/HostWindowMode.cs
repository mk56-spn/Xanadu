using SDL3;
using Xanadu.Ui.Systems;

namespace Xanadu.Host;

/// <summary>Puts the window in a mode (windowed, fullscreen, borderless) through SDL.</summary>
internal static class HostWindowMode
{
    /// <summary>
    /// Windowed: a decorated window at the launch size. Fullscreen: SDL
    /// exclusive fullscreen at the display's current mode. Borderless: SDL
    /// desktop fullscreen, a borderless window covering the whole display.
    /// <paramref name="width"/> and <paramref name="height"/> are the launch size a window goes back to.
    /// </summary>
    public static unsafe void Apply(IntPtr window, WindowMode mode, uint width, uint height)
    {
        uint display = SDL.SDL_GetDisplayForWindow(window);
        switch (mode)
        {
            case WindowMode.Fullscreen:
                SDL.SDL_SetWindowBordered(window, true);
                SDL.SDL_DisplayMode* current = SDL.SDL_GetCurrentDisplayMode(display);
                if (current is not null)
                    SDL.SDL_SetWindowFullscreenMode(window, ref *current);
                SDL.SDL_SetWindowFullscreen(window, true);
                break;
            case WindowMode.Borderless:
                // Desktop fullscreen: no mode of its own, the window covers the
                // display at the desktop's resolution.
                SDL.SDL_SetWindowFullscreenMode(window, ref System.Runtime.CompilerServices.Unsafe.NullRef<SDL.SDL_DisplayMode>());
                SDL.SDL_SetWindowFullscreen(window, true);
                break;
            default:
                SDL.SDL_SetWindowFullscreen(window, false);
                SDL.SDL_SetWindowBordered(window, true);
                SDL.SDL_SetWindowSize(window, (int)width, (int)height);
                break;
        }
        SDL.SDL_SyncWindow(window);
    }
}
