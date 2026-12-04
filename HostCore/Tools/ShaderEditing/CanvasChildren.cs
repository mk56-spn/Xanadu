using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The editor's own canvas items: each a new item under the one it draws over.</summary>
internal static class CanvasChildren
{
    /// <summary>A new canvas item under <paramref name="parent"/>, drawn after what is already under it.</summary>
    public static Handle Child(Handle parent)
    {
        Handle item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, parent);
        return item;
    }
}
