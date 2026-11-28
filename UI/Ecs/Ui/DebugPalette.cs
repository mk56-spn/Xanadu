using Xanadu.Core.Theme;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// Every colour the debug views use, wherever they live: the F3 stats, the F4 bounds
/// and tree, the F2 shader tuner, the F6 hitboxes and the F1 frame rate. Add a colour here, not in a view.
/// Each is a paint (<see cref="UiPaint"/>) naming its own block of the GPU table, the same under every theme; the
/// values are <see cref="DebugColours"/>.
/// </summary>
public static class DebugPalette
{
    // Panels.
    public static readonly Color Panel = UiPaint.Role(UiPaint.Slot.DebugPanel);
    public static readonly Color PanelBorder = UiPaint.Role(UiPaint.Slot.DebugPanelBorder);
    public static readonly Color Title = UiPaint.Role(UiPaint.Slot.DebugTitle);
    public static readonly Color Header = UiPaint.Role(UiPaint.Slot.DebugHeader);
    public static readonly Color Text = UiPaint.Role(UiPaint.Slot.DebugText);
    public static readonly Color TextDim = UiPaint.Role(UiPaint.Slot.DebugTextDim);
    public static readonly Color Selection = UiPaint.Role(UiPaint.Slot.DebugSelection);
    public static readonly Color Warning = UiPaint.Role(UiPaint.Slot.DebugWarning);

    // Frame rate: green at the target, through yellow and orange, to red at 60.
    public static readonly Color FpsGreen = UiPaint.Role(UiPaint.Slot.DebugFpsGreen);
    public static readonly Color FpsYellow = UiPaint.Role(UiPaint.Slot.DebugFpsYellow);
    public static readonly Color FpsOrange = UiPaint.Role(UiPaint.Slot.DebugFpsOrange);
    public static readonly Color FpsRed = UiPaint.Role(UiPaint.Slot.DebugFpsRed);

    // Controls.
    public static readonly Color Control = UiPaint.Role(UiPaint.Slot.DebugControl);
    public static readonly Color ControlText = UiPaint.Role(UiPaint.Slot.DebugControlText);

    // UI bounds.
    public static readonly Color ButtonFill = UiPaint.Role(UiPaint.Slot.DebugButtonFill);
    public static readonly Color ButtonBorder = UiPaint.Role(UiPaint.Slot.DebugButtonBorder);
    public static readonly Color ContainerFill = UiPaint.Role(UiPaint.Slot.DebugContainerFill);
    public static readonly Color ContainerBorder = UiPaint.Role(UiPaint.Slot.DebugContainerBorder);
    public static readonly Color SelectedFill = UiPaint.Role(UiPaint.Slot.DebugSelectedFill);
    public static readonly Color SelectedBorder = UiPaint.Role(UiPaint.Slot.DebugSelectedBorder);
    public static readonly Color HoveredFill = UiPaint.Role(UiPaint.Slot.DebugHoveredFill);
    public static readonly Color HoveredBorder = UiPaint.Role(UiPaint.Slot.DebugHoveredBorder);
    public static readonly Color Pin = UiPaint.Role(UiPaint.Slot.DebugPin);
    public static readonly Color PinOutline = UiPaint.Role(UiPaint.Slot.DebugPinOutline);

    // Playfield hitboxes.
    public static readonly Color PlayerHitbox = UiPaint.Role(UiPaint.Slot.DebugPlayerHitbox);
    public static readonly Color BlockHitbox = UiPaint.Role(UiPaint.Slot.DebugBlockHitbox);
    public static readonly Color SpikeHitbox = UiPaint.Role(UiPaint.Slot.DebugSpikeHitbox);
    public static readonly Color NoteReach = UiPaint.Role(UiPaint.Slot.DebugNoteReach);
    public static readonly Color HitboxFill = UiPaint.Role(UiPaint.Slot.DebugHitboxFill);

    /// <summary>
    /// A soft version of a text colour, for the glow behind it. A role or plain colour fades in the paint; a mix of
    /// roles can't carry a fade, so it resolves on the CPU first — exact, since the debug colours are the same under
    /// every theme.
    /// </summary>
    public static Color Glow(Color color) =>
        UiPaint.Faded(UiPaint.IsMix(color) ? UiPaint.Resolve(color, UiThemes.Default) : color, 0.5f);

    /// <summary>The colour of a frame rate: pure green from 240 up, pure red from 60 down.</summary>
    public static Color Fps(double fps)
    {
        const float red = 60f;
        const float orange = 120f;
        const float yellow = 180f;
        const float green = 240f;

        float value = (float)fps;
        if (value <= red)
            return FpsRed;
        if (value < orange)
            return UiPaint.Mix(FpsRed, FpsOrange, (value - red) / (orange - red));
        if (value < yellow)
            return UiPaint.Mix(FpsOrange, FpsYellow, (value - orange) / (yellow - orange));
        if (value < green)
            return UiPaint.Mix(FpsYellow, FpsGreen, (value - yellow) / (green - yellow));
        return FpsGreen;
    }
}

/// <summary>The debug views' colours as the GPU table holds them, in <see cref="UiPaint.Slot"/>'s debug order.</summary>
internal static class DebugColours
{
    public static readonly Color[] InOrder =
    [
        new(0.02f, 0.03f, 0.06f, 0.94f),
        new(0.45f, 0.6f, 0.85f, 0.8f),
        new("#ffc035"),
        new(0.55f, 0.7f, 1f),
        new(0.85f, 0.9f, 1f),
        new(0.55f, 0.6f, 0.7f),
        new(0.2f, 0.32f, 0.55f, 0.55f),
        new(1f, 0.45f, 0.4f),
        Palette.Success,
        new("#facc15"),
        Palette.Warning,
        new("#ef4444"),
        Palette.Muted,
        Colors.White,
        new(1f, 0.2f, 0.2f, 0.16f),
        new(1f, 0.3f, 0.3f, 0.8f),
        new(1f, 0.8f, 0.2f, 0.10f),
        new(1f, 0.85f, 0.25f, 0.7f),
        new(0.2f, 0.9f, 1f, 0.3f),
        new(0.3f, 0.95f, 1f),
        new(0.4f, 1f, 0.5f, 0.22f),
        new(0.45f, 1f, 0.55f),
        new(0.3f, 1f, 0.45f, 0.95f),
        new(0.05f, 0.2f, 0.08f, 0.95f),
        Palette.Success,
        Palette.Rose,
        Palette.Warning,
        Palette.Accent,
        new(1f, 1f, 1f, 0.1f),
    ];
}
