using SDL = SDL3.SDL;

namespace Xanadu.Host;

/// <summary>The pointer's look on the window: the hand while something under it would be followed like a link, else the system's own.</summary>
internal static class HostCursor
{
    private static IntPtr _hand;
    private static object? _over;

    /// <summary><paramref name="link"/> has the pointer on something to follow, or no longer has; only the last to say so puts the arrow back.</summary>
    public static void Hand(object link, bool on)
    {
        if (on == (_over == link))
            return;
        if (on)
        {
            if (_hand == IntPtr.Zero)
                _hand = SDL.SDL_CreateSystemCursor(SDL.SDL_SystemCursor.SDL_SYSTEM_CURSOR_POINTER);
            _over = link;
            SDL.SDL_SetCursor(_hand);
        }
        else
        {
            _over = null;
            SDL.SDL_SetCursor(SDL.SDL_GetDefaultCursor());
        }
    }
}
