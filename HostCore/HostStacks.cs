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
    /// <summary>The stack's module name: its path from <c>Spine/</c> down without <c>.xs</c>, dots between folders.</summary>
    public static string ModuleOf(string stack)
    {
        string path = stack.Replace('\\', '/').Trim('/');
        if (path.EndsWith(".xs", StringComparison.Ordinal))
            path = path[..^".xs".Length];
        int spine = path.IndexOf("Spine/", StringComparison.Ordinal);
        if (spine >= 0)
            path = path[(spine + "Spine/".Length)..];
        return path.Replace('/', '.');
    }

    /// <summary>Compiles the stack into a plan (its entry file is <c>use &lt;module&gt;;</c>).</summary>
    public static SpinePlan Compile(string stack)
    {
        string module = ModuleOf(stack);
        return SpineModules.CompileWithImports([("stack.xs", $"use {module};\n")], GamePaths.Full("Assets/Shaders/Spine"));
    }
}
