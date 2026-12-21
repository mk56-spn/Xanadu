using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Faint coloured boxes wrapped behind XSlang <c>system</c> blocks, fragment functions (<c>shade</c> or functions
/// called from <c>each fragment</c>), and <c>each fragment</c> blocks inside draw systems. Colours track the active
/// theme's <see cref="UiCodeRole.System"/> and <see cref="UiCodeRole.Fragment"/> slots on the GPU.
/// </summary>
internal static class EditorBands
{
    private static readonly Color SystemFill = UiPaint.Faded(UiCodeRole.System, 0.055f);
    private static readonly Color SystemEdge = UiPaint.Faded(UiCodeRole.System, 0.35f);
    private static readonly Color FragmentFill = UiPaint.Faded(UiCodeRole.Fragment, 0.065f);
    private static readonly Color FragmentEdge = UiPaint.Faded(UiCodeRole.Fragment, 0.38f);

    public static List<TextBand> Find(string text, IEnumerable<string> others)
    {
        var bands = new List<TextBand>();
        foreach (OutlineEntry entry in SlangOutline.Find(text, others))
        {
            if (entry.Kind == OutlineKind.System)
                bands.Add(new TextBand(entry.FirstLine, entry.LastLine, SystemFill, SystemEdge));
            else if (entry.Kind == OutlineKind.Fragment)
                bands.Add(new TextBand(entry.FirstLine, entry.LastLine, FragmentFill, FragmentEdge));
        }

        foreach ((int first, int last) in SlangOutline.FragmentBlocks(text))
            bands.Add(new TextBand(first, last, FragmentFill, FragmentEdge, Inset: 8));

        foreach (int line in SlangOutline.ListStepLines(text))
            bands.Add(new TextBand(line, line, SystemFill, SystemEdge, Inset: 4));

        return bands;
    }
}
