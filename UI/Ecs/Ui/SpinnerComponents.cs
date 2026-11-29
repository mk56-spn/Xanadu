using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>A turning ring in a colour, filling its node's box (<see cref="UiNode.Spinner"/>).</summary>
public struct UiSpinner(Color colour) : IComponent
{
    public Color Colour = colour;

    /// <summary>Seconds it has been shown.</summary>
    public float Age;
}

/// <summary>The spinner <see cref="UiNode.Busy"/> put over a node.</summary>
public struct UiBusySpinner : ITag;

/// <summary>A material a node gets once the host has it ready to draw (<see cref="UiNode.Deferred"/>).</summary>
public struct UiDeferred(CanvasMaterial material) : IComponent
{
    public CanvasMaterial Material = material;
}
