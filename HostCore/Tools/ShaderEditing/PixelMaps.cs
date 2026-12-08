using System.Collections.Generic;
using System.Globalization;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The IDE's pixel maps, one at a time, each a tag on the session: the undefined-behaviour map
/// (<see cref="UndefinedShown"/>), the value map of the variable the caret's line sets (<see cref="ValuesShown"/>) and
/// the per-pixel cost map (<see cref="CostShown"/>). The open file compiles instrumented for the one that is on, and
/// the range the GPU saw last frame shows at the end of its line: the value's low and high, a pixel function's cycles.
/// </summary>
internal sealed class PixelMaps
{
    /// <summary>The line (from 0) the value map shows, its variable (null when the line sets none), and the cost map's heads.</summary>
    private int _line = -1;
    private string? _name;
    private List<int> _heads = [];

    /// <summary>The open file's text as it compiles under the map that is on; <paramref name="caret"/> is its caret's line, from 0.</summary>
    public string Instrument(Entity session, string text, string label, int caret)
    {
        (_name, _heads) = (null, []);
        if (session.Tags.Has<UndefinedShown>())
            return UndefinedChecks.Instrument(text, label, out _);
        if (session.Tags.Has<ValuesShown>())
        {
            _line = caret;
            return ValueMap.Instrument(text, label, caret + 1, out _name);
        }

        return session.Tags.Has<CostShown>() ? CostMap.Instrument(text, label, out _heads) : text;
    }

    /// <summary>Each frame: true when the value map is on and the caret has left the line it shows, so the code must compile again.</summary>
    public bool Follow(Entity session, int caret) => session.Tags.Has<ValuesShown>() && caret != _line;

    /// <summary>Typed Spine instrumentation for the active pixel map (null when none).</summary>
    public SpineInstrumentation? ForSpine(Entity session, string text, int caret)
    {
        if (session.Tags.Has<CostShown>())
            return SpineInstrumentation.Cost();
        if (session.Tags.Has<ValuesShown>())
        {
            _line = caret;
            string[] lines = text.Split('\n');
            if ((uint)caret < (uint)lines.Length && ValueMap.Instrument(text, "spine", caret + 1, out _name) is not null && _name is not null)
                return SpineInstrumentation.Value(_name);
        }
        return null;
    }

    /// <summary>Last frame's ranges at the ends of their lines (from 0), from the frame's reported lists or Spine outbox.</summary>
    public Dictionary<int, string> Ranges(Entity session, MaterialReports? reports, SpinePreview? spine = null)
    {
        var lines = new Dictionary<int, string>();
        bool values = session.Tags.Has<ValuesShown>() && _name is not null, cost = session.Tags.Has<CostShown>() && (_heads.Count > 0 || spine?.Active == true);
        if (!values && !cost)
            return lines;
        ReadOnlySpan<byte> list = default;
        bool read = reports?.TryGet(FrameRanges.List, out list) == true;
        if (values)
        {
            (float Low, float High)? range = spine?.Active == true ? spine.ReadRange(ValueMap.Slot) : (read ? FrameRanges.Read(list, ValueMap.Slot) : null);
            lines[_line] = range is var (low, high)
                ? $"{_name}: {Number(low)} … {Number(high)} on the pixels it reached"
                : $"{_name}: no pixel reached it, or it isn't a number";
        }
        if (cost)
        {
            (float Low, float High)? range = spine?.Active == true ? spine.ReadRange(CostMap.Slot) : (read ? FrameRanges.Read(list, CostMap.Slot) : null);
            if (range is var (fewest, most))
            {
                if (_heads.Count > 0)
                    foreach (int head in _heads)
                        lines[head - 1] = $"cycles a pixel: {Number(fewest)} … {Number(most)}";
                else
                    lines[0] = $"cycles a pixel: {Number(fewest)} … {Number(most)}";
            }
        }
        return lines;
    }

    private static string Number(float value) =>
        Math.Abs(value) >= 10_000 ? (value / 1000).ToString("0.#k", CultureInfo.InvariantCulture) : value.ToString("0.####", CultureInfo.InvariantCulture);
}
