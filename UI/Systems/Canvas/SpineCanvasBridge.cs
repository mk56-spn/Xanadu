using System.Numerics;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// Typed <see cref="IGpuBridge"/> channel IDs and blittable row structs matching
/// <c>Assets/Shaders/Spine/ui/ui2d.xs</c> and <c>Assets/Shaders/Spine/engine/canvas.xs</c>
/// (Docs/xslang/spine.md §8.6).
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

    public static readonly InboxId<SpineCanvasDrawn> CanvasPoolIn = new("canvasPoolIn");
    public static readonly InboxId<SpineCanvasItemRow> CanvasItems = new("canvasItems");
    public static readonly InboxId<Vector4> CanvasPaints = new("canvasPaints");

    public static readonly OutboxId<SpineHitRow> Hits = new("hits");
    public static readonly OutboxId<ResidentPointer> PointerIns = new("pointerIns", PerEntity: true);
    public static readonly OutboxId<Vector4> LaidBoxes = new("laidBoxes", PerEntity: true);
}

[StructLayout(LayoutKind.Sequential)]
public struct SpineUiRowUpdate
{
    public uint EntityId;
    /// <summary>Its parent's entity, or none (0xFFFFFFFF): <c>ui2d_ingest</c> files it under it in the GPU entity tree.</summary>
    public uint ParentId;
    public uint Owner;
    /// <summary>Its index among its parent's children, which <c>ui2d</c> lays them out in (spine.md §9.4e).</summary>
    public uint Index;
    public uint Flags;
    public uint ContainerFlags;
    public uint ContainerAlign;
    public uint FlexFlags;
    /// <summary>Its place in the tree's paint order (z, then walk order): the pointer hits the highest it is over.</summary>
    public uint PaintRank;
    private uint _pad0, _pad1, _pad2;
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
    public uint Presses;

    /// <summary>Its mount's z, and when the walk reached it: where its rows paint among the other trees' (z first).</summary>
    public int Z;
    public uint Sequence, Pad0;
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

/// <summary>
/// <c>engine.canvas</c>'s <c>CanvasItemRow</c>: a row's <c>CanvasItem</c>, or with <see cref="Gone"/> its removal. Where
/// it paints among every tree's rows, and where its primitives land, the GPU works out from its tree, paint rank and z.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct SpineCanvasItemRow
{
    public const uint Gone = 1u;

    /// <summary><see cref="ItemClips"/> bits: its own clip cuts it; its material's look draws it in place of its recording.</summary>
    public const uint Clips = 1u, IsLook = 4u;

    public uint Entity, Flags, Pad0, Pad1;
    public Vector4 Basis, Origin, Tint, Clip;
    public uint PoolFirst, PoolCount, ItemClips, TakesInput;
    public uint Theme, State, HoverAtBits, PressAtBits;
    public Vector4 DrawnBox;

    /// <summary>Its z in its tree; a look's first primitive colour, a half4 pair (maybe a theme role), which colours the look.</summary>
    public int Z;
    public uint LookColourLo, LookColourHi, Pad2;
}

[StructLayout(LayoutKind.Sequential)]
public readonly record struct SpineHitRow(uint Bid, uint Unused0, uint Unused1, uint Frame);

/// <summary>Offscreen Surface view descriptor mapping a subtree root to a Spine Surface entity link.</summary>
public readonly record struct SpineSurfaceView(string Name, Handle Root, Transform2D Transform, uint TargetSurfaceId);
