using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>Waiting: spinners, busy nodes and rects whose material loads off the frame.</summary>
public readonly partial struct UiNode
{
    /// <summary>A turning ring.</summary>
    public UiNode Spinner(float size = UiMetrics.SpinnerSize) =>
        Rect(Transparent, size: new Vector2(size)).With(new UiSpinner(Roles.Text));

    /// <summary>Puts a spinner in the middle of this node, over what it shows, or takes it away again.</summary>
    public UiNode Busy(bool busy = true)
    {
        if (IsNull)
            return this;

        Entity shown = default;
        foreach (Entity child in _entity.ChildEntities)
        {
            if (child.Tags.Has<UiBusySpinner>())
                shown = child;
        }

        if (busy && shown.IsNull)
        {
            // Raised, so it is over what else draws in the node (the shader tool's preview).
            Spinner().IgnoreLayout().Raised().Entity.AddTag<UiBusySpinner>();
        }
        else if (!busy && !shown.IsNull)
            UiLayout.DeleteSubtree(shown);

        return this;
    }

    /// <summary>
    /// A box a shader draws into once the host has compiled it, off the frame; a spinner until then. Nothing is
    /// compiled while the box is hidden.
    /// </summary>
    public UiNode Deferred(CanvasMaterial material, Vector2 size) =>
        Rect(Roles.Inset, size: size).With(new UiDeferred(material)).Busy();
}
