using MoonWorks.Graphics;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using Color = Xanadu.Core.Maths.Color;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Renders an <see cref="EffectPreview"/> item at its declared <c>[Target(w, h)]</c>
/// pixel resolution into an offscreen target and displays it centered at its exact
/// aspect ratio inside the preview box. The stack draws into the target with no camera;
/// the preview's pan and zoom move and scale the shown image instead, so a zoom magnifies
/// the target's own pixels about the pointer. When a stack has no <c>[Target]</c>, this is
/// inactive and the item draws directly under the backdrop as usual.
/// </summary>
internal sealed class PreviewSizedTarget(CanvasRenderer renderer, Handle backdrop, Handle item) : IDisposable
{
    private (int Width, int Height)? _size;
    private Texture? _target;
    private Handle _shown;
    private Handle _display;
    private Rect2 _area;
    private Vector4 _camera = Identity;

    /// <summary>The camera that leaves everything where it is drawn: no offset, zoom 1.</summary>
    public static readonly Vector4 Identity = new(0, 0, 1, 0);

    public bool Active => _size is not null;

    /// <summary>The texture drawn into at the declared size; null when inactive.</summary>
    public Texture? Texture => _target;

    /// <summary>The declared size drawn at; null when inactive.</summary>
    public (int Width, int Height)? Size => _size;

    /// <summary>The rect the effect's item should draw into: <c>(0, 0, W, H)</c> when sized, else <paramref name="area"/>.</summary>
    public Rect2 ItemRect(Rect2 area) =>
        _size is { } s ? new Rect2(0f, 0f, s.Width, s.Height) : area;

    /// <summary>Updates the declared target size; returns true if the item's geometry needs to be rebuilt.</summary>
    public bool SetSize((int Width, int Height)? size)
    {
        if (size == _size)
            return false;

        ReleaseTarget();
        _size = size;

        if (size is { } s)
        {
            _target = renderer.CreateTarget($"preview {s.Width}x{s.Height}", (uint)s.Width, (uint)s.Height);
            _shown = renderer.Shown(_target);
            if (!_display.IsValid)
            {
                _display = CanvasServer.Current.CreateItem();
                CanvasServer.Current.SetParent(_display, backdrop);
            }
            CanvasServer.Current.SetVisible(_display, true);
            CanvasServer.Current.SetParent(item, default);
            renderer.AddOffscreen(item, _target);
            PlaceDisplay();
        }
        else
        {
            if (_display.IsValid)
                CanvasServer.Current.SetVisible(_display, false);
            CanvasServer.Current.SetParent(item, backdrop);
        }

        return true;
    }

    /// <summary>The preview's camera (offset x, offset y, zoom, 0), the shown image following it.</summary>
    public void UseCamera(Vector4 camera)
    {
        if (camera == _camera)
            return;
        _camera = camera;
        if (_size is not null)
            PlaceDisplay();
    }

    public void Place(Rect2 area)
    {
        _area = area;
        if (_size is not null)
            PlaceDisplay();
    }

    private void PlaceDisplay()
    {
        if (_size is not { } s || !_display.IsValid || !_shown.IsValid || _area.Size.X <= 0f || _area.Size.Y <= 0f)
            return;

        Rect2 rest = PreviewSize.Fit(_area, s.Width, s.Height);
        var fitted = new Rect2(rest.Position * _camera.Z + new Vector2(_camera.X, _camera.Y), rest.Size * _camera.Z);
        CanvasServer.Current.Clear(_display);
        CanvasServer.Current.AddTextureRegion(_display, fitted, new Rect2(0f, 0f, 1f, 1f), Colors.White, _shown);

        // Subtle 1px frame around the fitted target so transparent/dark icons still show their exact bounds.
        Vector2 p = fitted.Position;
        Vector2 e = fitted.End;
        Color frame = Palette.BorderStrong;
        CanvasServer.Current.AddLine(_display, new Vector2(p.X, p.Y), new Vector2(e.X, p.Y), frame, 1f, false);
        CanvasServer.Current.AddLine(_display, new Vector2(e.X, p.Y), new Vector2(e.X, e.Y), frame, 1f, false);
        CanvasServer.Current.AddLine(_display, new Vector2(e.X, e.Y), new Vector2(p.X, e.Y), frame, 1f, false);
        CanvasServer.Current.AddLine(_display, new Vector2(p.X, e.Y), new Vector2(p.X, p.Y), frame, 1f, false);
    }

    private void ReleaseTarget()
    {
        if (_target is null)
            return;
        renderer.RemoveOffscreen(item);
        renderer.Textures.Remove(_shown.Id);
        _target.Dispose();
        _target = null;
        _shown = default;
    }

    public void Dispose()
    {
        ReleaseTarget();
        if (_display.IsValid)
        {
            CanvasServer.Current.Free(_display);
            _display = default;
        }
    }
}
