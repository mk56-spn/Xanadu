using System;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;

namespace Xanadu.Host;

/// <summary>
/// Which Spine stack a host exe runs from a command line or a path: a module name, <c>learn/scene</c>, or its path
/// under the shader folder (<c>Spine/learn/scene</c>, <c>Assets/Shaders/Spine/learn/scene.xs</c>), compiled as the
/// one module the entry file <c>use</c>s. Shared by the game exe's <c>--stack</c> and the level editor.
/// </summary>
internal static class HostStacks
{
    /// <summary>The stack's module name: its path from <c>Spine/</c> or <c>Frames/</c> down without <c>.xs</c>, dots between folders.</summary>
    public static string ModuleOf(string stack)
    {
        string path = stack.Replace('\\', '/').Trim('/');
        if (path.EndsWith(".xs", StringComparison.Ordinal))
            path = path[..^".xs".Length];
        foreach (string folder in new[] { "Spine/", "Frames/" })
            if (path.IndexOf(folder, StringComparison.Ordinal) is >= 0 and var at)
                path = path[(at + folder.Length)..];
        return path.Replace('/', '.');
    }

    /// <summary>
    /// Compiles the stack into a plan: a frame-list world from <c>Assets/Shaders/Frames</c> when it is there, else a Spine
    /// stack (its entry file is <c>use &lt;module&gt;;</c>).
    /// </summary>
    public static SpinePlan Compile(string stack)
    {
        string module = ModuleOf(stack);
        return SpineModules.CompileFrames(module, GamePaths.Full("Assets/Shaders/Frames")) ?? SpineModules.CompileWithImports([("stack.xs", $"use {module};\n")], GamePaths.Full("Assets/Shaders/Spine"));
    }
}
