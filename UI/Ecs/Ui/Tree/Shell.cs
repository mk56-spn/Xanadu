using Xanadu.Core.Theme;

namespace Xanadu.Ui.Ecs.Ui.Tree;

/// <summary>
/// An editor's frame as containers, the same in every tool so the hands know it (<see cref="EditorShellMetrics"/>):
/// a header across the top, then a row of the tool strip, the left panel, the centre (growing) and the right panel,
/// and the footer across the bottom. Each region is a stack the spec builds; what goes in it is the spec given for
/// it (<see cref="Header"/>, <see cref="Strip"/>, …), stretched to fill it, and a region with none is left out. The
/// left and right panels and the footer sit behind splits (<see cref="UiSplit"/>): dragged, they fold away under half
/// their least, and a double press puts the size they were built with back. A region is the node its spec builds,
/// sized and backed by the shell, not a stack around it (every stack is a level layout waits on), so the spec's own
/// grow is the shell's to set; read it from its <c>…Region</c> node once built, a split's from its <c>…Split</c> node.
/// The strip's buttons sit in a box on it.
/// <paramref name="leftLeast"/> is the least the left panel is dragged to, for content that can't get narrower.
/// </summary>
public sealed class Shell(
    float left = EditorShellMetrics.RightPanelWidth,
    float right = EditorShellMetrics.RightPanelWidth,
    float footer = 0,
    float leftLeast = Shell.MinSide)
    : UiSpec(grow: 1, stretch: true)
{
    /// <summary>The least a side panel is dragged to, and the least the centre keeps.</summary>
    public const float MinSide = 180, MinCentre = 360;

    /// <summary>The least the footer is dragged to, and the least the row above it keeps.</summary>
    public const float MinFooter = 96, MinBody = 240;

    /// <summary>The shell is the screen's page itself (<see cref="UiNode.Page()"/>), added straight to a layer, rather than a stack in one.</summary>
    public bool Page { get; init; }

    public UiSpec? Header { get; init; }
    public UiSpec? Strip { get; init; }
    public UiSpec? Left { get; init; }
    public UiSpec? Centre { get; init; }
    public UiSpec? Right { get; init; }
    public UiSpec? Footer { get; init; }

    public UiNode HeaderRegion { get; private set; }
    public UiNode StripRegion { get; private set; }
    public UiNode LeftRegion { get; private set; }
    public UiNode CentreRegion { get; private set; }
    public UiNode RightRegion { get; private set; }
    public UiNode FooterRegion { get; private set; }
    public UiNode LeftSplit { get; private set; }
    public UiNode RightSplit { get; private set; }
    public UiNode FooterSplit { get; private set; }

    protected override UiNode Create(UiNode parent)
    {
        UiNode shell = (Page ? parent.Page() : parent.Column()).Cross(StackCrossAlignment.Stretch);
        if (Header is not null)
            HeaderRegion = Region(shell, Header).Grow(0).Height(EditorShellMetrics.HeaderHeight)
                .Pad(EditorShellMetrics.HeaderPad).Backing();

        UiNode body = shell.Row().Height(0).Grow().Clip().Cross(StackCrossAlignment.Stretch);
        if (Strip is not null)
        {
            // The buttons sit together in a box of their own, not loose on the backing.
            StripRegion = body.Column().Width(EditorShellMetrics.StripWidth).Pad(EditorShellMetrics.StripDockPad * 2).Backing();
            Region(StripRegion, Strip).Pad(EditorShellMetrics.StripDockPad).Solid();
        }
        if (Left is not null)
        {
            LeftRegion = Region(body, Left).Grow(0).Width(left).Backing();
            LeftSplit = body.Split(leftLeast, MinCentre, left, folds: true);
        }

        CentreRegion = Region(body, Centre).Grow();
        if (Right is not null)
        {
            RightSplit = body.Split(MinSide, MinCentre, right, next: true, folds: true);
            RightRegion = Region(body, Right).Grow(0).Width(right).Backing();
        }

        if (Footer is not null)
        {
            FooterSplit = shell.Split(MinFooter, MinBody, footer, next: true, folds: true);
            FooterRegion = Region(shell, Footer).Grow(0).Height(footer).Backing();
        }

        return shell;
    }

    /// <summary>A region: its content's own node, or an empty column for none.</summary>
    private static UiNode Region(UiNode parent, UiSpec? content) =>
        content is null ? parent.Column() : content.Build(parent);
}
