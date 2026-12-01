using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>A shape's other instances over the preview (Docs/shader-ide.md K1): faint outlines, one node each, kept and reused.</summary>
internal sealed class GhostOutlines(UiNode frame)
{
    private static readonly Color Ghost = Palette.PrimarySoft with { A = 0.3f };

    private readonly List<UiNode> _outlines = [];

    /// <summary>Outlines <paramref name="ghosts"/> as <paramref name="view"/> shows them; the outlines left over hide.</summary>
    public void Show(IReadOnlyList<ChainHandles> ghosts, PanZoom view)
    {
        while (_outlines.Count < ghosts.Count)
            _outlines.Add(frame.Shape([Vector2.Zero, Vector2.One], default, Ghost, 1f).IgnoreLayout());
        for (int i = 0; i < _outlines.Count; i++)
        {
            UiLayout.SetHidden(_outlines[i].Entity, i >= ghosts.Count);
            if (i < ghosts.Count)
                _outlines[i].Reshape([.. ShapeLooks.Outline(ghosts[i]).Select(view.Shown)]);
        }
    }
}
