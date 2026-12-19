using Xanadu.Core.Items;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Curve preset and segment/corner actions for <see cref="XifEditorSystem"/>,
/// kept separate so the editor system stays within its line budget.
/// </summary>
internal static class XifEditorCurves
{
    public static bool TryRun(ref XifEditor editor, Xif item, XifPolygon? selected, XifEditorActionKind kind)
    {
        switch (kind)
        {
            case XifEditorActionKind.AddPill:
                AddPreset(ref editor, item, XifCurvePreset.Pill, "PILL");
                return true;
            case XifEditorActionKind.AddCapsule:
                AddPreset(ref editor, item, XifCurvePreset.Capsule, "CAPSULE");
                return true;
            case XifEditorActionKind.AddTeardrop:
                AddPreset(ref editor, item, XifCurvePreset.Teardrop, "TEARDROP");
                return true;
            case XifEditorActionKind.AddCrescent:
                AddPreset(ref editor, item, XifCurvePreset.Crescent, "CRESCENT");
                return true;
            case XifEditorActionKind.ToggleSegmentCurve:
                ToggleSegment(ref editor, selected);
                return true;
            case XifEditorActionKind.SmoothCorner:
                Smooth(ref editor, selected);
                return true;
            default:
                return false;
        }
    }

    private static void AddPreset(ref XifEditor editor, Xif item, XifCurvePreset preset, string label)
    {
        int added = -1;
        XifEditorRequest.Edit(editor, () => added = XifCurveEditing.AddPreset(item, preset));
        editor.Polygon = added;
        editor.Point = 0;
        editor.View = default;
        editor.Status = $"{label} ADDED · DRAG POINTS AND CONTROLS";
    }

    private static void ToggleSegment(ref XifEditor editor, XifPolygon? selected)
    {
        if (selected is not { Kind: XifShapeKind.Curve })
        {
            editor.Status = "STRAIGHT/CURVE WORKS ON CURVE SHAPES";
            return;
        }
        int point = editor.Point;
        bool? curved = null;
        XifEditorRequest.Edit(editor, () => curved = XifCurveEditing.ToggleSegmentStraight(selected, point));
        editor.Status = curved == true ? "SEGMENT CURVED" : "SEGMENT STRAIGHTENED";
    }

    private static void Smooth(ref XifEditor editor, XifPolygon? selected)
    {
        if (selected is not { Kind: XifShapeKind.Curve })
        {
            editor.Status = "SMOOTH CORNER WORKS ON CURVE SHAPES";
            return;
        }
        int point = editor.Point;
        bool changed = false;
        XifEditorRequest.Edit(editor, () => changed = XifCurveEditing.SmoothCorner(selected, point));
        editor.Status = changed ? "CORNER SMOOTHED" : "CORNER ALREADY SMOOTH";
    }
}
