using System.Collections.Generic;
using System.Linq;
using System.Text;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Commands on the OUTPUT footer dock.</summary>
internal enum OutputDockCommand { PickLine }

/// <summary>
/// The footer OUTPUT dock: the last frame's GPU prints of the open stack (<see cref="PrintNodes"/>), in the order the
/// GPU made them, each naming its file and line and opening it there when pressed. Paused, the frame holds still.
/// </summary>
internal sealed class OutputDock : IDisposable
{
    /// <summary>How often the list is read again: prints change every frame, eyes don't.</summary>
    private const float Refresh = 0.25f;

    private readonly UiNode _root, _summary;
    private UiNode _list;
    private readonly IDisposable _presses;
    private List<(PrintSite Site, string Text)> _shown = [];
    private int? _picked;
    private double _next;
    private string _signature = "";

    public OutputDock(EntityStore entities, UiNode footerSlot)
    {
        _root = footerSlot.Column().Grow().Pad(UiMetrics.Space.Xs).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        UiNode header = _root.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Stretch();
        header.Text("OUTPUT", UiType.Small).DimText();
        _summary = header.Text("", UiType.Small).DimText().Grow();
        _root.Add(new Scroll(grow: 1, stretch: true) { new Custom(p => _list = p.Column().Gap(2).Cross(StackCrossAlignment.Stretch)) });
        _presses = UiCommandEvents.OnPressed<OutputDockCommand>(entities, (_, press, _) => _picked = press.Arg);
    }

    public void Update(ShaderCodeEditor code, bool open, float time)
    {
        if (_picked is { } picked)
        {
            _picked = null;
            if (picked >= 0 && picked < _shown.Count)
                code.ShowPlace(_shown[picked].Site.Label, _shown[picked].Site.Line);
        }
        if (!open || time < _next)
            return;
        _next = time + Refresh;

        IReadOnlyList<PrintSite> sites = code.PrintSites;
        string said;
        List<(PrintSite Site, string Text)> lines = [];
        if (sites.Count == 0)
            said = "No prints: import debug; then print(\"…{}\", value) in a pass or shade.";
        else if (code.Material?.Reports.TryGetValue(PrintNodes.Ring, out byte[]? bytes) != true || bytes is null)
            said = code.CompiledStack?.Build is null
                ? "print reports from a stack with a graph(); this one only shades."
                : "waiting for the GPU…";
        else
        {
            lines = PrintNodes.Read(bytes, sites, out int total);
            said = total > lines.Count
                ? $"{total} prints last frame, the first {lines.Count} shown"
                : $"{total} print{(total == 1 ? "" : "s")} last frame";
        }

        _summary.SetText(said);
        string signature = said + "\n" + string.Join('\n', lines.Select(line => line.Text));
        if (signature == _signature)
            return;
        _signature = signature;
        _shown = lines;
        Rebuild();
    }

    private void Rebuild()
    {
        UiLayout.DeleteChildren(_list.Entity);
        var place = new StringBuilder();
        for (int k = 0; k < _shown.Count; k++)
        {
            (PrintSite site, string text) = _shown[k];
            place.Clear().Append(site.Label[(site.Label.LastIndexOf('/') + 1)..]).Append(':').Append(site.Line);
            UiNode row = _list.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Stretch();
            row.Button(place.ToString(), UiType.Small).Height(PlanRows.RowHeight).Quiet()
                .Tooltip("Open the print's line").With(UiCommand.Of(OutputDockCommand.PickLine, k));
            row.Text(text, UiType.Small).Grow();
        }
    }

    public void Dispose() => _presses.Dispose();
}
