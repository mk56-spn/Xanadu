using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>
/// F3's GPU tab: the host's GPU world as <see cref="IGpuWorldView"/> draws it. The pane is the viewer's texture; it
/// hands the viewer the pointer over it and a press, scrolls its rows a page at a time with PageUp / PageDown, and
/// keeps it drawing only while the tab is up.
/// </summary>
internal sealed class GpuWorldPane(IGpuWorldView? view, IOverlayPageSource? paging)
{
    /// <summary>Rows a page scrolls; the viewer shows this many.</summary>
    private const int PageRows = 28;

    private UiNode _image;
    private bool _held, _upHeld, _downHeld;

    public UiSpec Spec() => view is null
        ? new Label("no GPU world in this app", UiType.Body, ink: Ink.Dim)
        : new Custom(parent => _image = parent.Image(view.Texture, view.Size).With(new PointerAt()).Input());

    /// <summary>Whether the tab is up: a hidden pane is disabled.</summary>
    private bool Shown => !_image.Entity.IsNull && _image.Entity.Enabled;

    public void Update()
    {
        if (view is null)
            return;
        view.Showing = Shown;
        if (!Shown)
            return;

        PointerAt at = _image.Entity.GetComponent<PointerAt>();
        bool press = at.Held && !_held && at.Over;
        _held = at.Held;
        view.Point(at.Fraction * view.Size, press);

        if (paging is null)
            return;
        bool up = paging.PreviousPressed(), down = paging.NextPressed();
        if (up && !_upHeld)
            view.Scroll(-PageRows);
        if (down && !_downHeld)
            view.Scroll(PageRows);
        _upHeld = up;
        _downHeld = down;
    }

    /// <summary>The panels are going: the viewer stops drawing.</summary>
    public void Close()
    {
        if (view is not null)
            view.Showing = false;
        _image = default;
    }
}
