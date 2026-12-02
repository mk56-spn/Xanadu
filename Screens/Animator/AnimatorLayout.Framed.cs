using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Model.Animator.Intents;
using Xanadu.Model.Levels;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Screens.Animator;

/// <summary>
/// Framed Mode UI: the simplified context-only right panel (POSE, SHAPE, LOOK)
/// and the bottom Visual Pose Strip that replaces the full timeline.
/// </summary>
public static partial class AnimatorLayout
{
    private const float FramedControlGap = 4f;

    /// <summary>
    /// Simplified right panel for Framed Mode: only POSE, SHAPE, and LOOK
    /// collapsible sections. Starts hidden until Framed Mode is entered.
    /// </summary>
    private static void BuildFramedPanel(UiBuilder ui, EditorShellRects shell, ref Refs refs)
    {
        Vector2 size = shell.RightPanel.Size;
        ui.Container(Vector2.Zero, size, StackDirection.Vertical,
            color: UiRole.Surface, padding: UiTheme.ContainerPadding / 2,
            main: StackMainAlignment.Start, takesInput: true);
        UiLayout.SetHidden(ui.Current, true);
        refs.Ui.Framed.FramedPanel = ui.Current;

        ui.Container(Vector2.Zero, new Vector2(ListWidth, size.Y - UiTheme.ContainerPadding),
            StackDirection.Vertical, clip: true, color: UiRole.Surface, takesInput: false);
        Entity viewport = ui.Current;
        ui.Container(Vector2.Zero, new Vector2(ListWidth, 4), StackDirection.Vertical,
            spacing: UiTheme.ContainerSpacing, color: Clear,
            cross: StackCrossAlignment.Center, autoHeight: true,
            main: StackMainAlignment.Start);

        BuildFramedPoseSection(ui);
        BuildFramedShapeSection(ui, ref refs);
        BuildFramedLookSection(ui, ref refs);

        ui.End();
        ui.End();
        viewport.AddComponent(new ScrollOffset());
        ui.End();
    }

    private static void BuildFramedPoseSection(UiBuilder ui)
    {
        ui.Collapsible("POSE", ButtonWidth, spacing: FramedControlGap, headerHeight: RigRowHeight);
        SliderRow(ui, "YAW", AnimatorSliderValue.BodyYaw, -1f, 1f, 0f, "0.00",
            "Turn the body left/right (2.5D shoulder/hip shift + foreshortening)");
        SliderRow(ui, "LEAN", AnimatorSliderValue.BodyLean, -1f, 1f, 0f, "0.00",
            "Pitch the spine forward or back");
        SliderRow(ui, "TWIST", AnimatorSliderValue.BodyTwist, -1f, 1f, 0f, "0.00",
            "Counter-rotate shoulders against hips");
        SliderRow(ui, "SQUASH", AnimatorSliderValue.BodySquash, -1f, 1f, 0f, "0.00",
            "Volume-preserving squash and stretch");
        SmallRow(ui, ("FLIP L\u2194R", new MirrorPose()), ("RESET BODY", new ResetBodyPose()));
        SmallRow(ui, ("FLIP BEND", new FlipBend()), ("PLANT FEET", new PlantFeet()));
        ui.EndCollapsible();
    }

    private static void BuildFramedShapeSection(UiBuilder ui, ref Refs refs)
    {
        ui.Collapsible("SHAPE", ButtonWidth, spacing: FramedControlGap, headerHeight: RigRowHeight);

        // Part switcher: <  PART NAME  >
        ui.Container(Vector2.Zero, new Vector2(ButtonWidth, RowHeight), spacing: FramedControlGap, color: Clear);
        const float navW = 28f;
        Action(ui, "<", new StepPartSelection(-1), new Vector2(navW, RowHeight), UiTheme.SmallFontSize);
        refs.Ui.Framed.PartTitle = ui.Text("NO PART",
            new Vector2(ButtonWidth - navW * 2 - FramedControlGap * 2, RowHeight),
            UiTheme.SmallFontSize, UiRole.Accent, TextAlign.Center);
        Action(ui, ">", new StepPartSelection(1), new Vector2(navW, RowHeight), UiTheme.SmallFontSize);
        ui.End();

        SmallRow(ui, ("EDIT BEZIER / POLY", new EditXif()));
        SmallRow(ui,
            ("+ PILL", new FramedAddPrimitive(XifCurvePreset.Pill)),
            ("+ CAPSULE", new FramedAddPrimitive(XifCurvePreset.Capsule)));
        SmallRow(ui,
            ("+ DROP", new FramedAddPrimitive(XifCurvePreset.Teardrop)),
            ("+ ARC", new FramedAddPrimitive(XifCurvePreset.Crescent)));

        // Bridge mode selector: PIN / TORSO / LIMB
        ui.Container(Vector2.Zero, new Vector2(ButtonWidth, RowHeight), spacing: FramedControlGap, color: Clear);
        float bw = (ButtonWidth - FramedControlGap * 2) / 3f;
        var bSize = new Vector2(bw, RowHeight);
        refs.Ui.Framed.BridgeNoneButton = Action(ui, "PLAIN", new FramedSetBridge(null), bSize, UiTheme.SmallFontSize);
        refs.Ui.Framed.BridgeTorsoButton = Action(ui, "TORSO", new FramedSetBridge(RigBridgeKind.TorsoQuad), bSize, UiTheme.SmallFontSize);
        refs.Ui.Framed.BridgeLimbButton = Action(ui, "LIMB", new FramedSetBridge(RigBridgeKind.LimbTube), bSize, UiTheme.SmallFontSize);
        ui.End();

        refs.Ui.Framed.ClipMaskButton = Action(ui, "CLIP TO PARENT", new FramedToggleClipMask(),
            new Vector2(ButtonWidth, RowHeight), UiTheme.SmallFontSize);
        ui.EndCollapsible();
    }

    private static void BuildFramedLookSection(UiBuilder ui, ref Refs refs)
    {
        ui.Collapsible("LOOK (SHADER)", ButtonWidth, spacing: FramedControlGap, headerHeight: RigRowHeight);

        IReadOnlyList<XifShaderPreset> swatches = XifShaderPresets.All;
        var buttons = new Entity[swatches.Count];
        float halfW = (ButtonWidth - FramedControlGap) / 2f;
        var cellSize = new Vector2(halfW, RowHeight);
        for (int i = 0; i < swatches.Count; i += 2)
        {
            ui.Container(Vector2.Zero, new Vector2(ButtonWidth, RowHeight), spacing: FramedControlGap, color: Clear);
            buttons[i] = Action(ui, swatches[i].Name, new FramedApplySwatch(swatches[i].Name), cellSize, UiTheme.SmallFontSize);
            if (i + 1 < swatches.Count)
                buttons[i + 1] = Action(ui, swatches[i + 1].Name, new FramedApplySwatch(swatches[i + 1].Name), cellSize, UiTheme.SmallFontSize);
            ui.End();
        }
        refs.Ui.Framed.SwatchButtons = buttons;

        ui.Container(Vector2.Zero, new Vector2(ButtonWidth, RowHeight), spacing: FramedControlGap, color: Clear);
        refs.Ui.Framed.ShaderFitButton = Action(ui, "[FIT] BOUNDS", new FramedToggleShaderFit(), cellSize, UiTheme.SmallFontSize);
        Action(ui, "CLEAR SHADER", new FramedClearShader(), cellSize, UiTheme.SmallFontSize);
        ui.End();

        ui.EndCollapsible();
    }

    /// <summary>
    /// Horizontal Visual Pose Strip docked at the bottom in Framed Mode (takes
    /// the timeline's place). The header holds pose card actions and FPS/Loop;
    /// the card strip below is drawn by <see cref="Xanadu.Drawers.Animator.AnimatorPoseStripDrawSystem"/>.
    /// </summary>
    private static void BuildPoseStrip(UiBuilder ui, Vector2 screen, ref Refs refs)
    {
        float width = screen.X - Margin * 2;
        ui.Container(Vector2.Zero, new Vector2(width, BottomHeight),
            StackDirection.Vertical, color: UiRole.Surface, padding: 10,
            takesInput: true, main: StackMainAlignment.Start);
        UiLayout.SetHidden(ui.Current, true);
        refs.Ui.Framed.PoseStrip = ui.Current;

        float h = AnimatorPoseStripLayout.HeaderHeight;
        ui.Container(Vector2.Zero, new Vector2(width - 20, h), color: Clear);

        EdgeGroup(ui, new Vector2(0, 0.5f), h, TimelineButtonGap, 0);
        var transport = new Vector2(AnimatorTimelineModel.TransportButtonWidth, h);
        IconAction(ui, "PL", "play", new StartPlaying(), transport);
        IconAction(ui, "ST", "stop", new StopPlaying(), transport);
        HeaderButton(ui, "+ NEW POSE", new AddPoseCard(), 94f);
        HeaderButton(ui, "DUP", new DuplicatePoseCard(), 48f);
        HeaderButton(ui, "DEL", new DeletePoseCard(), 48f);
        HeaderButton(ui, "MIRROR L\u2194R", new MirrorPose(), 96f);
        refs.Ui.Framed.PoseStripCaption = ui.Text("", new Vector2(360f, h),
            UiTheme.SmallFontSize, UiRole.TextDim, TextAlign.Left);
        ui.End();

        EdgeGroup(ui, new Vector2(1, 0.5f), h, TimelineButtonGap, 0);
        refs.Ui.Framed.PoseStripFpsButton = HeaderButton(ui, "12 FPS", new CyclePoseFps(), 72f);
        refs.Ui.Framed.PoseStripLoopButton = HeaderButton(ui, "LOOP", new ToggleLoop(), 68f);
        ui.End();

        ui.End();
        ui.End();
    }
}
