using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The IDE's pixel inspector (<see cref="PixelInspect"/>): while it is on, a press on the preview (or a drag across
/// it) picks a pixel, a cross marks it, and every value the open file's pixel functions work out there shows at the end
/// of its line, a colour swatch in front of a vector of three or four. The open file compiles instrumented while it is on.
/// </summary>
internal sealed class PixelInspector
{
    private const float Arm = 9, Gap = 3;

    /// <summary>Starts inspecting at a pixel of the canvas, its centre (<c>--inspect=x,y</c>), for verification shots.</summary>
    public static Vector2? Start { get; set; }

    private readonly UiNode _frame, _cross;
    private bool _on, _compiledOn;
    private Vector2? _at;

    public PixelInspector(EntityStore entities)
    {
        UiNode layer = UiNode.Layer(entities, default, UiLayers.ShaderPreviewHandles, null, UiStage.Full).Theme(UiThemes.Tools);
        _frame = layer.Column().IgnoreLayout();
        _cross = _frame.Shape([Vector2.Zero, Vector2.One], default, Palette.Accent, 1.5f, closed: false).IgnoreLayout();
        _cross.Hidden();
    }

    public bool On => _on;

    /// <summary>Turns it on or off; true when it is now on.</summary>
    public bool Flip() => _on = !_on;

    /// <summary>The open file's text as it compiles: instrumented while inspecting.</summary>
    public string Instrument(string text) => _on ? PixelInspect.Instrument(text, out _) : text;

    /// <summary>
    /// Each frame: <paramref name="held"/> is a press over the preview, <paramref name="probe"/> the canvas and the
    /// pointer's pixel on it (<see cref="PreviewHandles.Probe"/>), <paramref name="view"/> how the canvas shows in
    /// <paramref name="preview"/>. Sets the uniform and the marker; true when the code must compile again.
    /// </summary>
    public bool Follow(IEditorPreview shown, Rect2 preview, PanZoom view, Vector4 probe, bool held)
    {
        if (Start is { } start)
            (Start, _on, _at) = (null, true, start + new Vector2(0.5f));
        if (_on && held)
            _at = new Vector2(probe.Z, probe.W);
        bool showing = _on && _at is not null;
        // Half a shown pixel either way, so one pixel answers at any zoom.
        shown.UseProbe(PixelInspect.Uniform, showing ? new Vector4(_at!.Value, 1, 0.51f / Math.Max(view.Zoom, 1e-3f)) : Vector4.Zero);
        _cross.Hidden(!showing);
        if (showing)
        {
            _frame.Box(preview);
            Vector2 c = view.Shown(_at!.Value - new Vector2(probe.X, probe.Y) * 0.5f);
            _cross.Reshape([c + new Vector2(-Arm, 0), c - new Vector2(Gap, 0), c, c - new Vector2(0, Gap), c + new Vector2(0, -Arm),
                c - new Vector2(0, Gap), c, c + new Vector2(Gap, 0), c + new Vector2(Arm, 0), c + new Vector2(Gap, 0), c,
                c + new Vector2(0, Gap), c + new Vector2(0, Arm)]);
        }

        bool changed = _compiledOn != _on;
        _compiledOn = _on;
        return changed;
    }

    /// <summary>
    /// Each frame: the values at the pixel at the ends of their lines, in every group showing the open file
    /// (<paramref name="label"/>), and the pixel maps' <paramref name="ranges"/> on lines holding no value.
    /// </summary>
    public void Show(IEnumerable<EditorGroup> groups, MaterialReports? reports, IReadOnlyList<DebugSite> sites, string label, Dictionary<int, string> ranges)
    {
        Dictionary<int, (string Text, Color? Swatch)> values = Values(reports, sites, label);
        foreach ((int line, string range) in ranges)
            values.TryAdd(line, (range, null));
        foreach (EditorGroup group in groups)
            group.Host.SetInspectInlays(group.OnMain ? values : []);
    }

    /// <summary>The values at the pixel on the lines (from 0) of the file <paramref name="label"/> names, from the frame's prints.</summary>
    private Dictionary<int, (string Text, Color? Swatch)> Values(MaterialReports? reports, IReadOnlyList<DebugSite> sites, string label)
    {
        var lines = new Dictionary<int, (string, Color?)>();
        if (!_on || _at is null || reports?.TryGet(DebugNodes.Ring, out ReadOnlySpan<byte> ring) != true)
            return lines;
        foreach ((int line, (string text, int times)) in PixelInspect.ByLine(DebugNodes.Read(ring, sites, out _), label))
            lines[line - 1] = (times > 1 ? $"{text}  ×{times}" : text, Swatch(text));
        return lines;
    }

    /// <summary>A colour for "name = (r, g, b[, a])": three or four numbers, each clamped to 0..1.</summary>
    private static Color? Swatch(string text)
    {
        int open = text.IndexOf("= (", StringComparison.Ordinal);
        if (open < 0 || !text.EndsWith(')'))
            return null;
        string[] parts = text[(open + 3)..^1].Split(", ");
        if (parts.Length < 3)
            return null;
        var values = new float[4] { 0, 0, 0, 1 };
        for (int k = 0; k < parts.Length; k++)
        {
            if (!float.TryParse(parts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                return null;
            values[k] = Math.Clamp(value, 0, 1);
        }

        return new Color(values[0], values[1], values[2], values[3]);
    }
}
