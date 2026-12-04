using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The stacks an <see cref="EffectPreview"/> draws beside, under or over the open one, as their folders have them.</summary>
internal static class PreviewCompanions
{
    /// <summary>Another stack from its folder, drawn under <paramref name="parent"/> as it is on disk, after what is there.</summary>
    public static (Handle Item, CanvasMaterial Material) Companion(string stack, string flag, Handle parent)
    {
        Handle made = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(made, parent);
        CanvasMaterial material = FromFolder(stack, flag);
        CanvasServer.Current.SetMaterial(made, material);
        return (made, material);
    }

    /// <summary>A stack as its folder has it, by its path or its name under <c>Assets/Shaders</c>.</summary>
    public static CanvasMaterial FromFolder(string stack, string flag)
    {
        string path = stack.StartsWith("Assets/", StringComparison.Ordinal) ? stack : "Assets/Shaders/" + stack;
        string folder = GamePaths.Full(path);
        if (!ShaderStack.IsStack(folder))
            throw new ArgumentException($"{flag}: no stack {stack} under Assets/Shaders");
        return CanvasMaterial.FromSource(path, ShaderStack.Compose(path, ShaderStack.Read(folder)));
    }
}
