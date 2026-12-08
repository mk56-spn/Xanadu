using System.Numerics;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// Typed <see cref="IGpuBridge"/> channel IDs and blittable row structs matching
/// <c>Assets/Shaders/Spine/Systems/ui2d.xs</c> and <c>Assets/Shaders/Spine/Systems/engine/canvas.xs</c>
/// (Docs/xslang/spine.md §8.3).
/// </summary>
public static class SpineCanvasBridge
{
    public const uint UiFlagIgnores      = 1u << 0;
    public const uint UiFlagHasDropdown  = 1u << 1;
    public const uint UiFlagHasFlex      = 1u << 2;
    public const uint UiFlagFlexStretches = 1u << 3;
    public const uint UiFlagFlexClamped  = 1u << 4;
    public const uint UiFlagFlexGrows    = 1u << 5;
    public const uint UiFlagIsContainer  = 1u << 6;
    public const uint UiFlagFits         = 1u << 7;
    public const uint UiFlagKeepsTop     = 1u << 8;
    public const uint UiFlagKeepsLeft    = 1u << 9;
    public const uint UiFlagHasScroll    = 1u << 10;
    public const uint UiFlagHasAnchor    = 1u << 11;
    public const uint UiFlagHasTransform = 1u << 12;
    public const uint UiFlagClips        = 1u << 13;
    public const uint UiFlagHidden       = 1u << 14;
    public const uint UiFlagTakesInput   = 1u << 15;
    public const uint UiFlagDespawn      = 1u << 31;

    public static readonly InboxId<SpineUiRowUpdate> UiRows = new("uiRows");
    public static readonly InboxId<SpineUiTreeMount> UiTrees = new("uiTrees");
    public static readonly InboxId<SpineUiLevelParent> UiLevelParents = new("uiLevelParents");
    public static readonly InboxId<uint> UiLevelStarts = new("uiLevelStarts");
    public static readonly InboxId<uint> UiChildOrder = new("uiChildOrder");

    public static readonly InboxId<SpineCanvasDrawn> CanvasPoolIn = new("canvasPoolIn");
    public static readonly InboxId<SpineCanvasPlacing> CanvasCpuInstances = new("canvasCpuInstances");
    public static readonly InboxId<SpineCanvasEntry> CanvasEntries = new("canvasEntries");
    public static readonly InboxId<SpineCanvasPiece> CanvasPieces = new("canvasPieces");
    public static readonly InboxId<Vector4> CanvasPaints = new("canvasPaints");

    public static readonly OutboxId<SpineHitRow> Hits = new("hits");
    public static readonly OutboxId<ResidentPointer> PointerIns = new("pointerIns");
    public static readonly OutboxId<Vector4> LaidBoxes = new("laidBoxes");
}

[StructLayout(LayoutKind.Sequential)]
public struct SpineUiRowUpdate
{
    public uint EntityId;
    public uint ParentId;
    public uint Owner;
    public uint Rank;
    public uint Flags;
    public uint ContainerFlags;
    public uint ContainerAlign;
    public uint FlexFlags;
    public Vector4 Box;
    public Vector4 PosTurnOpacity;
    public Vector4 ContainerMetrics;
    public Vector4 FlexNaturalMin;
    public Vector4 FlexMaxGrow;
    public Vector4 AnchorPtPivot;
    public Vector4 AnchorInsetDrop;
    public Vector4 PoseBasis;
    public Vector4 PoseOrigin;
    public Vector4 TweenOffsetScale;
    public Vector4 TweenTurnFade;
}

[StructLayout(LayoutKind.Sequential)]
public struct SpineUiTreeMount
{
    public Vector4 Basis;
    public Vector4 Origin;
    public Vector4 Tint;
    public Vector4 Clip;
    public uint FirstRow, FirstEntry, Entries, FirstInstance;
    public uint FirstPiece, FirstRunSlot, DrawnThisFrame, Rows;
    public uint Presses, Pad0, Pad1, Pad2;
}

[StructLayout(LayoutKind.Sequential)]
public struct SpineUiLevelParent
{
    public uint EntityId, TreeFirstRow, OrderStart, ChildCount;
    public Vector4 Container;
}

[StructLayout(LayoutKind.Sequential)]
public struct SpineCanvasDrawn
{
    public Vector4 A;
    public Vector4 B;
    public Vector4 Uv;
    public Vector4 Clip;
    public uint C0Lo, C0Hi, C1Lo, C1Hi;
    public uint C2Lo, C2Hi, KindFlags, TexSlot;
    public Vector4 Extra;
}

[StructLayout(LayoutKind.Sequential)]
public struct SpineCanvasPlacing
{
    public Vector4 Basis;
    public Vector4 Origin;
    public Vector4 Tint;
    public Vector4 Clip;
    public uint PoolFirst, PoolCount, OutFirst, TexFirst;
    public uint Flags, OpaqueFirst, Unused, DepthBase;
    public uint Theme, State, HoverAtBits, PressAtBits;
    public Vector4 Drawn;
    public Vector4 Box;
}

[StructLayout(LayoutKind.Sequential)]
public struct SpineCanvasEntry
{
    public uint Slot, Out, SlotBase, Piece;
    public uint Tree, Pad0, Pad1, Pad2;
}

[StructLayout(LayoutKind.Sequential)]
public struct SpineCanvasPiece
{
    public uint OutBase, DepthBase, OpaqueBase, Unused;
}

[StructLayout(LayoutKind.Sequential)]
public readonly record struct SpineHitRow(uint Bid, uint Unused0, uint Unused1, uint Frame);

/// <summary>Offscreen Surface view descriptor mapping a subtree root to a Spine Surface entity link.</summary>
public readonly record struct SpineSurfaceView(string Name, Handle Root, Transform2D Transform, uint TargetSurfaceId);
