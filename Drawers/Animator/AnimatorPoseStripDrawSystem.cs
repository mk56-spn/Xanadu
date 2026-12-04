using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core.Theme;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Drawers.Animator;

/// <summary>
/// Draws the Framed Mode horizontal Visual Pose Strip onto the bottom timeline
/// canvas: each pose card shows its index, hold count, right-edge hold handle,
/// and a live mini silhouette thumbnail of the posed character.
/// </summary>
public sealed class AnimatorPoseStripDrawSystem(IRectCanvas canvas, Handle target)
    : QuerySystem<AnimatorDocument, AnimatorUi, AnimatorFramedState>
{
    private static readonly Color CardBg = Palette.SurfaceDeep;
    private static readonly Color CardActiveBg = new("#152232");
    private static readonly Color CardHoverBg = Palette.SurfaceInset;
    private static readonly Color CardBorder = Palette.BorderStrong;
    private static readonly Color CardActiveBorder = Palette.Accent;
    private static readonly Color CardHoverBorder = Palette.Info;
    private static readonly Color ThumbActive = Palette.Text;
    private static readonly Color ThumbIdle = new(Palette.Text, 0.78f);
    private static readonly Color HoldBadgeBg = new(Palette.SurfaceRaised, 0.92f);
    private static readonly Color DropMarker = Palette.Lime;
    private static readonly Color EdgeHighlight = Palette.Warning;

    private readonly XifDrawer _thumbDrawer = new();
    private int _version = -1;

    protected override void OnUpdate()
    {
        foreach (Entity session in Query.ToEntityList())
        {
            AnimatorUi ui = session.GetComponent<AnimatorUi>();
            if (ui.Framed.PoseStrip.IsNull || !ui.Framed.PoseStrip.Enabled)
                continue;

            AnimatorDocument doc = session.GetComponent<AnimatorDocument>();
            if (doc.Version != _version)
            {
                _version = doc.Version;
                _thumbDrawer.Forget();
            }

            AnimatorFramedState framed = session.GetComponent<AnimatorFramedState>();
            Rect2 stripArea = AnimatorGeometry.PanelArea(ui.Framed.PoseStrip);
            if (stripArea.Size.X <= 0f || stripArea.Size.Y <= 0f)
                continue;

            RigClip? clip = AnimatorSession.CurrentClip(doc);
            List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, framed.Fps);
            int active = AnimatorPoseStrip.ActiveCardIndex(cards, doc.Runtime.CurrentTime);

            for (int i = 0; i < cards.Count; i++)
            {
                Rect2 rect = AnimatorPoseStripLayout.CardRect(stripArea, i, framed.ScrollX);
                if (rect.End.X < stripArea.Position.X || rect.Position.X > stripArea.End.X)
                    continue;
                DrawCard(doc.Package, clip, cards[i], rect, i == active, i == framed.HoverCard,
                    i == framed.HoverEdgeCard || (framed.DragKind == PoseStripDragKind.HoldEdge && framed.DragCard == i));
            }

            if (framed.DragKind == PoseStripDragKind.Reorder && framed.DropIndex >= 0 && framed.DropIndex < cards.Count)
            {
                Rect2 targetRect = AnimatorPoseStripLayout.CardRect(stripArea, framed.DropIndex, framed.ScrollX);
                float x = framed.DropIndex > framed.DragCard ? targetRect.End.X + 3f : targetRect.Position.X - 3f;
                canvas.DrawLine(target, new Vector2(x, targetRect.Position.Y), new Vector2(x, targetRect.End.Y), DropMarker, 3f);
            }
        }
    }

    private void DrawCard(
        RigPackage package,
        RigClip? clip,
        PoseCard card,
        Rect2 rect,
        bool active,
        bool hovered,
        bool edgeHot)
    {
        Color bg = active ? CardActiveBg : hovered ? CardHoverBg : CardBg;
        Color border = active ? CardActiveBorder : hovered ? CardHoverBorder : CardBorder;
        canvas.DrawRect(target, rect, bg);
        canvas.DrawRectOutlines(target, [rect], border);

        // Live mini silhouette thumbnail in the card body.
        Rect2 thumbBox = new(
            rect.Position + new Vector2(6f, 20f),
            new Vector2(rect.Size.X - 16f, Math.Max(24f, rect.Size.Y - 44f)));
        RigPose pose = clip is not null ? RigSampler.Sample(package, clip, card.Time) : RigPose.For(package);
        DrawThumbnail(package, pose, thumbBox, active ? ThumbActive : ThumbIdle);

        // Top-left card index badge.
        canvas.DrawTextStyledLeft(
            target,
            new Rect2(rect.Position + new Vector2(6f, 3f), new Vector2(44f, 16f)),
            $"#{card.Index + 1}",
            active ? Palette.Accent : Palette.TextDim,
            11);

        // Bottom hold count bar.
        Rect2 footer = new(new Vector2(rect.Position.X + 1f, rect.End.Y - 21f), new Vector2(rect.Size.X - 2f, 20f));
        canvas.DrawRect(target, footer, HoldBadgeBg);
        canvas.DrawTextStyledLeft(
            target,
            new Rect2(footer.Position + new Vector2(6f, 2f), new Vector2(footer.Size.X - 16f, 16f)),
            $"{card.HoldFrames}f  ·  {card.Time:0.00}s",
            active ? Palette.Text : Palette.TextMuted,
            10);

        // Right-edge hold resize grip.
        float gx = rect.End.X - 5f;
        float gy0 = rect.Position.Y + rect.Size.Y * 0.35f;
        float gy1 = rect.Position.Y + rect.Size.Y * 0.65f;
        canvas.DrawLine(target, new Vector2(gx, gy0), new Vector2(gx, gy1),
            edgeHot ? EdgeHighlight : Palette.BorderStrong, edgeHot ? 2.5f : 1.5f);
    }

    private void DrawThumbnail(RigPackage package, RigPose pose, Rect2 box, Color color)
    {
        Transform2D[] world = RigRig.WorldBones(package, pose);
        if (world.Length == 0)
            return;

        // Compute bounding box in rig space from bone positions (padded for art).
        Vector2 min = world[0].Origin;
        Vector2 max = world[0].Origin;
        for (int i = 1; i < world.Length; i++)
        {
            Vector2 p = world[i].Origin;
            min = new Vector2(MathF.Min(min.X, p.X), MathF.Min(min.Y, p.Y));
            max = new Vector2(MathF.Max(max.X, p.X), MathF.Max(max.Y, p.Y));
        }
        const float pad = 34f;
        min -= new Vector2(pad, pad);
        max += new Vector2(pad, pad);
        Vector2 span = max - min;
        float scale = MathF.Min(box.Size.X / MathF.Max(span.X, 1f), box.Size.Y / MathF.Max(span.Y, 1f));
        Vector2 rigCenter = (min + max) * 0.5f;
        Vector2 boxCenter = box.Position + box.Size * 0.5f;
        // Placement maps rig -> card: p' = boxCenter + (p - rigCenter) * scale.
        Transform2D placement = new(new Vector2(scale, 0f), new Vector2(0f, scale), boxCenter - rigCenter * scale);

        if (package.Attachments.Count > 0)
        {
            Transform2D[] attachments = RigRig.WorldAttachments(package, pose, world);
            _thumbDrawer.DrawRig(canvas, target, package, RigPlay.Of(pose), world, attachments, null, null,
                placement, scale, XifTint.Solid(color), new XifDrawer.PartFilter(FlatSilhouette: true));
        }
        else
        {
            // Fallback stick skeleton when the rig has no parts yet.
            for (int i = 0; i < world.Length; i++)
            {
                int parent = package.Skeleton.Bones[i].Parent;
                if (parent >= 0 && parent < world.Length)
                    canvas.DrawLine(target, placement * world[parent].Origin, placement * world[i].Origin, color, 2f);
            }
        }
    }
}
