using Xanadu.Core;
using MoonWorks.Graphics;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The picture a canvas stack's square shows while the stack isn't drawn in the tree (<see cref="PreviewRun"/>: paused, or
/// held back): a frame-sized target the stack draws into when it does run a frame, and an item showing the part of it the
/// square covered then, stretched over the square until it draws again.
/// </summary>
internal sealed class PreviewStill(CanvasRenderer renderer, Handle host)
{
    private Handle _item, _shown;
    private Rect2 _area;

    /// <summary>What the stack draws into; null until first <see cref="Make"/>.</summary>
    public Texture? Target { get; private set; }

    /// <summary>Where the square was when the target last drew.</summary>
    public Rect2 Drawn { get; private set; }

    /// <summary>The target and the item, made the first time either is needed.</summary>
    public void Make(Rect2 area)
    {
        if (Target is not null)
            return;
        Target = renderer.CreateTarget("paused preview");
        _shown = renderer.Shown(Target);
        _item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_item, host);
        (_area, Drawn) = (area, area);
        Show();
    }

    public void SetVisible(bool visible) => CanvasServer.Current.SetVisible(_item, visible);

    /// <summary>The square moved or grew.</summary>
    public void Place(Rect2 area)
    {
        _area = area;
        if (Target is not null)
            Show();
    }

    /// <summary>The target draws this frame, the square where it is now.</summary>
    public void Draws()
    {
        if (Drawn == _area)
            return;
        Drawn = _area;
        Show();
    }

    public void Show()
    {
        var frame = new Vector2(Target!.Width, Target.Height);
        Show(_shown, new Rect2(Drawn.Position / frame, Drawn.Size / frame));
    }

    /// <summary>Shows <paramref name="uv"/> of another picture over the square (a capture's).</summary>
    public void Show(Handle picture, Rect2 uv)
    {
        CanvasServer.Current.Clear(_item);
        CanvasServer.Current.AddTextureRegion(_item, _area, uv, Colors.White, picture);
    }

    public void Free()
    {
        if (Target is null)
            return;
        CanvasServer.Current.Free(_item);
        renderer.Textures.Remove(_shown.Id);
        Target.Dispose();
    }
}
