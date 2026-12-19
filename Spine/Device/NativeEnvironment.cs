using System.Runtime.InteropServices;

namespace Xanadu.Spine.Device;

/// <summary>
/// Environment variables native code reads (our layers, the Vulkan loader, the drivers). On Linux
/// <see cref="Environment.SetEnvironmentVariable(string, string)"/> only changes .NET's own copy, which C's getenv never
/// sees, and .NET doesn't see what setenv wrote.
/// </summary>
public static class NativeEnvironment
{
    [DllImport("libc", EntryPoint = "setenv")]
    private static extern int SetEnv(string name, string value, int overwrite);

    /// <summary>Sets a variable for native code and .NET both.</summary>
    public static void Set(string name, string value)
    {
        Environment.SetEnvironmentVariable(name, value);
        if (!OperatingSystem.IsWindows())
            SetEnv(name, value, 1);
    }

    /// <summary>Sets a variable for native code and .NET both, unless the user set it.</summary>
    public static void Default(string name, string value)
    {
        if (Environment.GetEnvironmentVariable(name) is null)
            Set(name, value);
    }
}
