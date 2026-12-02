using System.IO;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using SDL = SDL3.SDL;

namespace Xanadu.Host;

/// <summary>
/// Gives the window the game's icon (<c>Assets/icon.png</c>, made from
/// <c>Assets/icon.svg</c>). On Wayland SDL sends it through
/// <c>xdg_toplevel_icon_v1</c>, which KWin supports; compositors without it keep
/// their generic icon.
/// </summary>
internal static class HostWindowIcon
{
    public static unsafe void Apply(IntPtr window)
    {
        string path = GamePaths.Full("Assets/icon.png");
        if (!File.Exists(path))
            return;

        byte* pixels = ImageUtils.GetPixelDataFromBytes(File.ReadAllBytes(path), out uint width, out uint height, out _);
        if (pixels == null)
            return;
        try
        {
            ApplyPixels(window, (IntPtr)pixels, (int)width, (int)height);
        }
        finally
        {
            ImageUtils.FreePixelData(pixels);
        }
    }

    /// <summary>Updates the window's icon from an RGBA32 pixel buffer.</summary>
    public static unsafe void ApplyPixels(IntPtr window, IntPtr pixels, int width, int height)
    {
        if (window == IntPtr.Zero || pixels == IntPtr.Zero || width <= 0 || height <= 0)
            return;

        SDL.SDL_Surface* surface = SDL.SDL_CreateSurfaceFrom(width, height,
            SDL.SDL_PixelFormat.SDL_PIXELFORMAT_RGBA32, pixels, width * 4);
        if (surface == null)
            return;
        if (!SDL.SDL_SetWindowIcon(window, (IntPtr)surface))
            Console.WriteLine($"Window icon not set: {SDL.SDL_GetError()}");
        SDL.SDL_DestroySurface((IntPtr)surface);
    }
}
