using System;
using System.Runtime.ExceptionServices;
using SDL3;

namespace Xanadu.Host;

/// <summary>The GPU device was lost (VK_ERROR_DEVICE_LOST or SDL saying so): the host's tools recover instead of crashing.</summary>
internal sealed class DeviceLostException(string message) : Exception(message);

/// <summary>Whether an exception is the device being lost, and the message the driver/SDL gave for it.</summary>
internal static class DeviceLoss
{
    /// <summary>True when <paramref name="error"/> is or wraps a device-loss failure.</summary>
    public static bool Is(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            if (e is DeviceLostException)
                return true;
            if (e is InvalidOperationException or NullReferenceException && LooksLike(e.Message))
                return true;
        }
        return false;
    }

    /// <summary>Whether <paramref name="message"/> says the device was lost (SDL's Vulkan error strings carry VK_ERROR_DEVICE_LOST).</summary>
    public static bool LooksLike(string? message) =>
        !string.IsNullOrEmpty(message)
        && (message.Contains("device_lost", StringComparison.OrdinalIgnoreCase)
            || message.Contains("device lost", StringComparison.OrdinalIgnoreCase)
            || message.Contains("device-lost", StringComparison.OrdinalIgnoreCase));

    /// <summary>The device-loss exception under <paramref name="error"/>, or <paramref name="error"/> itself.</summary>
    public static Exception Cause(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
            if (e is DeviceLostException || LooksLike(e.Message))
                return e;
        return error;
    }

    /// <summary>The driver's words for <paramref name="error"/>, one line, short enough for the bar.</summary>
    public static string Describe(Exception error)
    {
        string message = Cause(error).Message.ReplaceLineEndings(" ").Trim();
        if (string.IsNullOrEmpty(message))
            message = "device lost";
        return message.Length > 160 ? message[..157] + "…" : message;
    }

    /// <summary>What SDL last reported as an error after a failed call; a device-loss failure or the call's own failure.</summary>
    public static Exception FromSdlError(string call)
    {
        string message = SDL.SDL_GetError();
        message = string.IsNullOrEmpty(message) ? $"{call} failed" : $"{call}: {message.ReplaceLineEndings(" ").Trim()}";
        return LooksLike(message) ? new DeviceLostException(message) : new InvalidOperationException(message);
    }

    /// <summary>Rethrows <paramref name="error"/> with its original stack intact (the exe that doesn't recover).</summary>
    public static void Rethrow(Exception error) => ExceptionDispatchInfo.Capture(error).Throw();
}
