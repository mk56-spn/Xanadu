using System.Collections.Generic;
using System.Numerics;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// A resident tree's columns, looked up once a flush, read into <c>ui2d</c>'s whole-row update
/// (<see cref="SpineUiRowUpdate"/>). Only what a row holds goes up, and which components it has; what follows from
/// them (fits, stretches, grows…) <c>ui2d</c> works out on the GPU. A column the tree never made reads as its rest.
/// </summary>
internal readonly struct SpineRowColumns(Dictionary<string, IResidentColumn> columns)
{
    private readonly ResidentColumn<Vector4>? _boxes = Find<Vector4>(columns, ResidentColumns.Boxes);
    private readonly ResidentColumn<Vector2>? _positions = Find<Vector2>(columns, ResidentColumns.Positions);
    private readonly ResidentColumn<float>? _turns = Find<float>(columns, ResidentColumns.Turns);
    private readonly ResidentColumn<float>? _opacities = Find<float>(columns, ResidentColumns.Opacities);
    private readonly ResidentColumn<ResidentPlace>? _poses = Find<ResidentPlace>(columns, ResidentColumns.GroupPoses);
    private readonly ResidentColumn<ResidentTween>? _tweens = Find<ResidentTween>(columns, ResidentColumns.TweenPoses);
    private readonly ResidentColumn<uint>? _clips = Find<uint>(columns, ResidentColumns.Clips);
    private readonly ResidentColumn<uint>? _takesInput = Find<uint>(columns, ResidentColumns.TakesInput);
    private readonly ResidentColumn<uint>? _ignores = Find<uint>(columns, ResidentColumns.IgnoresLayout);
    private readonly ResidentColumn<ResidentContainer>? _containers = Find<ResidentContainer>(columns, ResidentColumns.Containers);
    private readonly ResidentColumn<ResidentFlex>? _flexes = Find<ResidentFlex>(columns, ResidentColumns.Flexes);
    private readonly ResidentColumn<ResidentAnchor>? _anchors = Find<ResidentAnchor>(columns, ResidentColumns.Anchors);
    private readonly ResidentColumn<Vector2>? _dropdowns = Find<Vector2>(columns, ResidentColumns.DropdownLists);
    private readonly ResidentColumn<Vector2>? _scrolls = Find<Vector2>(columns, ResidentColumns.Scrolls);
    private readonly ResidentColumn<uint>? _hidden = Find<uint>(columns, Hidden);

    /// <summary>The host's own column: 1 while the row's item draws nothing.</summary>
    public const string Hidden = "hidden";

    private static ResidentColumn<T>? Find<T>(Dictionary<string, IResidentColumn> columns, string name) where T : unmanaged =>
        columns.TryGetValue(name, out IResidentColumn? column) ? column as ResidentColumn<T> : null;

    private static T At<T>(ResidentColumn<T>? column, int slot, T rest) where T : unmanaged => column is null ? rest : column[slot];

    public SpineUiRowUpdate Row(int slot, uint entity, uint parent, uint owner, uint index, uint paintRank)
    {
        Vector2 position = At(_positions, slot, Vector2.Zero);
        float turn = At(_turns, slot, 0f), opacity = At(_opacities, slot, 1f);
        ResidentPlace pose = At(_poses, slot, ResidentPlace.Identity);
        ResidentTween tween = At(_tweens, slot, ResidentTween.Identity);
        ResidentContainer container = At(_containers, slot, default(ResidentContainer));
        ResidentFlex flex = At(_flexes, slot, default(ResidentFlex));
        ResidentAnchor anchor = At(_anchors, slot, default(ResidentAnchor));
        Vector2 dropdown = At(_dropdowns, slot, Vector2.Zero), scroll = At(_scrolls, slot, Vector2.Zero);
        bool moved = turn != 0f || opacity != 1f || pose != ResidentPlace.Identity || tween != ResidentTween.Identity;

        uint flags = 0u;
        flags |= At(_ignores, slot, 0u) != 0u ? SpineCanvasBridge.UiFlagIgnores : 0u;
        flags |= dropdown != Vector2.Zero ? SpineCanvasBridge.UiFlagHasDropdown : 0u;
        flags |= scroll.X != 0f ? SpineCanvasBridge.UiFlagHasScroll : 0u;
        flags |= anchor.Flags != 0u ? SpineCanvasBridge.UiFlagHasAnchor : 0u;
        flags |= moved ? SpineCanvasBridge.UiFlagHasTransform : 0u;
        flags |= At(_clips, slot, 0u) != 0u ? SpineCanvasBridge.UiFlagClips : 0u;
        flags |= At(_hidden, slot, 0u) != 0u ? SpineCanvasBridge.UiFlagHidden : 0u;
        flags |= At(_takesInput, slot, 0u) != 0u ? SpineCanvasBridge.UiFlagTakesInput : 0u;

        return new SpineUiRowUpdate
        {
            EntityId = entity,
            ParentId = parent,
            Owner = owner,
            Index = index,
            PaintRank = paintRank,
            Flags = flags,
            ContainerFlags = container.Flags,
            ContainerAlign = container.Main | container.Cross << 8 | container.Columns << 16,
            FlexFlags = flex.Flags,
            Box = At(_boxes, slot, Vector4.Zero),
            PosTurnOpacity = new Vector4(position, turn, opacity),
            ContainerMetrics = new Vector4(container.Padding, container.Spacing, container.RowSpacing, container.Skew),
            FlexNaturalMin = new Vector4(flex.Natural, flex.Min.X, flex.Min.Y),
            FlexMaxGrow = new Vector4(flex.Max, flex.Grow, scroll.Y),
            AnchorPtPivot = new Vector4(anchor.Point, anchor.Pivot.X, anchor.Pivot.Y),
            AnchorInsetDrop = new Vector4(anchor.Inset, dropdown.X, dropdown.Y),
            PoseBasis = pose.Basis,
            PoseOrigin = pose.Origin,
            TweenOffsetScale = tween.OffsetScale,
            TweenTurnFade = tween.TurnFade,
        };
    }
}
