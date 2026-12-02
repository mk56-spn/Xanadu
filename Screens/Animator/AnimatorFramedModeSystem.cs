using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Items;
using Xanadu.Core.Theme;
using Xanadu.Logic.Animator.Commands;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Screens.Animator;

/// <summary>
/// Puts the shell in Framed Mode and back: hides the left properties panel, the
/// full rig tree, and the dope-sheet timeline; widens the viewport into the
/// freed left space; shows the simplified right panel (POSE / SHAPE / LOOK) and
/// the bottom Visual Pose Strip; and refreshes their readouts and active states.
/// </summary>
public sealed class AnimatorFramedModeSystem : QuerySystem<AnimatorFramedState, AnimatorUi>
{
    protected override void OnUpdate()
    {
        foreach (Entity session in Query.ToEntityList())
        {
            ref AnimatorFramedState framed = ref session.GetComponent<AnimatorFramedState>();
            AnimatorUi ui = session.GetComponent<AnimatorUi>();
            bool preview = AnimatorPreviewMode.IsOn(session);
            bool on = !preview && AnimatorWorkspaceCommands.Current(session) == AnimatorWorkspace.Framed;

            if (on != framed.Applied)
            {
                framed.Applied = on;
                if (!preview)
                    ApplyLayout(ui, on);
            }
            else if (preview)
            {
                // Preview mode owns its own full-width layout; ensure Framed panels stay hidden.
                UiLayout.SetHidden(ui.Framed.FramedPanel, true);
                UiLayout.SetHidden(ui.Framed.PoseStrip, true);
            }

            // Silhouette backdrop overrides the normal preview fill.
            if (!preview && !ui.Preview.IsNull && ui.Preview.HasComponent<FillColor>())
            {
                Color target = AnimatorModes.Of(session).Silhouette
                    ? SilhouetteBackdrop
                    : Palette.SurfaceDeep;
                ref FillColor fill = ref ui.Preview.GetComponent<FillColor>();
                if (fill.Value != target)
                {
                    fill.Value = target;
                    ui.Preview.AddTag<Dirty>();
                }
            }

            if (on)
                Present(session, ui, framed);
        }
    }

    public static readonly Color SilhouetteBackdrop = new(0.86f, 0.87f, 0.90f);

    private static void ApplyLayout(AnimatorUi ui, bool framed)
    {
        EditorShellRects shell = AnimatorLayout.Shell(ui.ScreenSize);
        Vector2 line = shell.StatusLine.Size;
        float mainHeight = shell.ToolStrip.Size.Y;

        // In Framed Mode, PropertiesPanel (left) is hidden so the viewport widens into its space.
        float viewportWidth = framed
            ? shell.Viewport.Size.X + shell.LeftPanel.Size.X
            : shell.Viewport.Size.X;
        Vector2 area = new(viewportWidth, mainHeight - line.Y);
        Vector2 status = new(viewportWidth, line.Y);

        UiLayout.SetHidden(ui.PropertiesPanel, framed);
        UiLayout.SetHidden(ui.RightPanel, framed);
        UiLayout.SetHidden(ui.Timeline, framed);
        UiLayout.SetHidden(ui.Framed.FramedPanel, !framed);
        UiLayout.SetHidden(ui.Framed.PoseStrip, !framed);

        // Hide the floating tab bodies while PropertiesPanel is hidden.
        if (framed && !ui.Tabs.IsNull && ui.Tabs.HasComponent<UiTabs>())
        {
            foreach (Entity body in ui.Tabs.GetComponent<UiTabs>().Bodies)
                UiLayout.SetHidden(body, true);
        }

        Resize(ui.ViewportColumn, new Vector2(viewportWidth, mainHeight));
        Resize(ui.Preview, area);
        Resize(ui.StatusLine, status);

        // Recenter the floating ViewBar over the resized viewport.
        if (!ui.ViewBar.IsNull && ui.ViewBar.HasComponent<Position>())
        {
            float left = shell.ToolStrip.End.X + (framed ? 0f : shell.LeftPanel.Size.X);
            float cx = left + viewportWidth * 0.5f;
            ref Position pos = ref ui.ViewBar.GetComponent<Position>();
            pos.Value = new Vector2(cx, pos.Value.Y);
            ui.ViewBar.AddTag<Dirty>();
        }
    }

    private static void Present(Entity session, AnimatorUi ui, in AnimatorFramedState framed)
    {
        AnimatorDocument doc = session.GetComponent<AnimatorDocument>();
        RigClip? clip = AnimatorSession.CurrentClip(doc);
        List<PoseCard> cards = AnimatorPoseStrip.ExtractCards(clip, framed.Fps);
        int active = AnimatorPoseStrip.ActiveCardIndex(cards, doc.Runtime.CurrentTime);
        int hold = active < cards.Count ? cards[active].HoldFrames : 1;

        string clipName = clip?.Id.ToUpperInvariant() ?? "NO CLIP";
        UiText.Set(ui.Framed.PoseStripCaption,
            $"{clipName}   ·   POSE {active + 1} / {cards.Count}   ·   HOLD {hold}f   ·   {doc.Runtime.CurrentTime:0.00}s");
        UiText.Set(ui.Framed.PoseStripFpsButton, $"{framed.Fps} FPS");
        if (!ui.Framed.PoseStripLoopButton.IsNull)
            UiNode.Wrap(ui.Framed.PoseStripLoopButton).Chosen(clip?.Loop ?? false);

        // Selected part state for SHAPE and LOOK sections.
        RigPackage package = doc.Package;
        int partIdx = session.GetComponent<AnimatorSelection>().Attachment;
        if (partIdx < 0 || partIdx >= package.Attachments.Count)
            partIdx = package.Attachments.Count > 0 ? 0 : -1;

        RigAttachment? part = partIdx >= 0 ? package.Attachments[partIdx] : null;
        UiText.Set(ui.Framed.PartTitle, part is null ? "NO PART" : part.Id.ToUpperInvariant());

        RigBridge? bridge = part?.Node.Get<RigBridge>();
        Highlight(ui.Framed.BridgeNoneButton, bridge is null);
        Highlight(ui.Framed.BridgeTorsoButton, bridge?.Kind == RigBridgeKind.TorsoQuad);
        Highlight(ui.Framed.BridgeLimbButton, bridge?.Kind == RigBridgeKind.LimbTube);

        bool clipped = part?.Node.Get<XifClipMask>()?.Enabled ?? false;
        Highlight(ui.Framed.ClipMaskButton, clipped);

        bool fit = part?.Node.Get<XifShader>()?.Fit ?? false;
        Highlight(ui.Framed.ShaderFitButton, fit);
    }

    private static void Highlight(Entity button, bool on)
    {
        if (!button.IsNull)
            UiNode.Wrap(button).Chosen(on);
    }

    private static void Resize(Entity entity, Vector2 size)
    {
        if (entity.IsNull || !entity.HasComponent<Rectangle>())
            return;
        entity.GetComponent<Rectangle>().Bounds = new Rect2(-size / 2, size);
        entity.AddTag<Dirty>();
        entity.AddTag<LayoutDirty>();
        if (!entity.Parent.IsNull && entity.Parent.HasComponent<UiContainer>())
            entity.Parent.AddTag<LayoutDirty>();
    }
}
