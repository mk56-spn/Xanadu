using System.Collections.Generic;
using Xanadu.Core.Theme;
using Xanadu.Spine;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The WORLD gauges at the top of RESOURCES while a Spine stack runs: how many entities live, and each cap of the
/// world (ids, archetypes, heap pool, commands and added values a playback) as used against what there is, a meter
/// each turning to the warning colour near full (<see cref="SpineWorldGauges"/>). A pool silently full is the classic
/// bug of a GPU-driven game; a full cap stops the world loudly (§10.6), and these show it coming. Hidden for other
/// stacks.
/// </summary>
internal sealed class WorldGauges
{
    /// <summary>Seconds between readings: the numbers come back a few frames late anyway.</summary>
    private const float Refresh = 0.25f;

    private readonly UiNode _column;
    private readonly UiNode _rows;
    private readonly UiNode _live;
    private readonly List<(UiNode Value, UiNode Meter)> _caps = [];
    private float _next;

    public WorldGauges(UiNode parent)
    {
        _column = parent.Column().Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch).Hidden();
        UiNode head = _column.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
        head.Text("WORLD", UiType.Small).DimText();
        // Texts that change grow into the row's room: one made empty takes no width of its own.
        _live = head.Text("", UiType.Small).DimText().Grow().Align(TextAlign.Right);
        _rows = _column.Column().Gap(UiMetrics.Space.Xxs).Cross(StackCrossAlignment.Stretch);
        _column.Rect(UiRole.EdgeSubtle, size: new Vector2(0, 1)).Stretch();
    }

    /// <summary>Shows <paramref name="gauges"/> (none: hidden), at most every <see cref="Refresh"/> seconds.</summary>
    public void Show(SpineWorldGauges? gauges)
    {
        float time = Environment.TickCount64 / 1000f;
        if (time < _next)
            return;
        _next = time + Refresh;
        _column.Hidden(gauges is null);
        if (gauges is null)
            return;

        _live.SetText($"{gauges.Live:N0} live");
        for (int i = 0; i < gauges.Caps.Count; i++)
        {
            SpineGauge cap = gauges.Caps[i];
            if (i == _caps.Count)
                _caps.Add(Make(cap.Name, cap.Meaning));
            _caps[i].Value.SetText($"{Short(cap.Used)} / {Short(cap.Cap)}");
            UiMeters.Set(_caps[i].Meter.Entity, cap.Share);
        }
    }

    /// <summary>A count in at most four figures: 950, 33.0k, 1.0M, 1.6G.</summary>
    private static string Short(long n) => n switch
    {
        < 1_000 => $"{n}",
        < 1_000_000 => $"{n / 1e3:0.#}k",
        < 1_000_000_000 => $"{n / 1e6:0.#}M",
        _ => $"{n / 1e9:0.#}G",
    };

    private (UiNode Value, UiNode Meter) Make(string name, string meaning)
    {
        UiNode row = _rows.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Tooltip(meaning);
        row.Text(name, UiType.Caption).DimText();
        UiNode value = row.Text("", UiType.Caption).Grow().Align(TextAlign.Right);
        UiNode meter = _rows.Meter(0f).Height(UiMetrics.Space.Xs);
        return (value, meter);
    }
}
