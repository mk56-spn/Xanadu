using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The INSPECTOR: what the selected pass or resource of the plan is. A resource shows its kind, size and life, the
/// passes that write it and the ones that read it; a pass shows what it is and runs, and what it writes and reads.
/// Every pass or resource named is a row that selects it. Hidden while nothing is selected; no taller than
/// <see cref="MostHeight"/>, scrolling past it, so a long list never pushes the panels under it away.
/// </summary>
internal sealed class PlanInspector
{
    private const float MostHeight = 320;

    private readonly UiNode _view, _column;
    private int _shown = -1;

    public PlanInspector(UiNode slot)
    {
        _view = slot.Column().MaxHeight(MostHeight).Clip().Cross(StackCrossAlignment.Stretch).Main(StackMainAlignment.Start)
            .With(new ScrollOffset()).Backing();
        _column = _view.Column().Pad(UiMetrics.Space.Sm).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        _view.Hidden();
    }

    public void Show(StackPlan plan)
    {
        if (plan.Version == _shown)
            return;
        _shown = plan.Version;
        UiLayout.DeleteChildren(_column.Entity);
        Entity picked = plan.Picked;
        _view.Hidden(picked.IsNull);
        if (picked.IsNull)
            return;

        _view.Entity.GetComponent<ScrollOffset>().Value = 0;

        PlanRows.Heading(_column, "INSPECTOR");
        _column.Text(picked.GetComponent<Name>().Value, UiType.Label).AccentText();
        if (plan.ResourceOf(picked) is { } resource)
        {
            _column.Text(PlanRows.Words(resource), UiType.Small).WrapText();
            Things(_column, "WRITTEN BY", picked.GetIncomingLinks<Writes>().Entities);
            Things(_column, "READ BY", picked.GetIncomingLinks<Reads>().Entities);
        }
        else if (plan.PassOf(picked) is { } pass)
        {
            _column.Text(PlanRows.Words(pass, plan.Runs(picked)), UiType.Small).WrapText();
            Things(_column, "WRITES", StackPlan.Targets(picked.GetRelations<Writes>()));
            Things(_column, "READS", StackPlan.Targets(picked.GetRelations<Reads>()));
        }
    }

    private static void Things(UiNode column, string heading, IEnumerable<Entity> things)
    {
        Entity[] listed = [.. things];
        PlanRows.Heading(column, listed.Length == 0 ? heading + ": nothing" : heading);
        foreach (Entity thing in listed)
            PlanRows.Row(column, thing, thing.GetComponent<Name>().Value, "Inspect it");
    }
}
