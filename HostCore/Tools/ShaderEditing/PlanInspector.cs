using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The INSPECTOR: what the selected pass or resource of the plan is. A resource shows its kind, size and life, the
/// passes that write it and the ones that read it; a pass shows what it is and runs, and what it writes and reads.
/// Every pass or resource named is a row that selects it. Hidden while nothing is selected.
/// </summary>
internal sealed class PlanInspector
{
    private readonly UiNode _column;
    private int _shown = -1;

    public PlanInspector(UiNode slot)
    {
        _column = slot.Column().Pad(UiMetrics.Space.Sm).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch).Backing();
        _column.Hidden();
    }

    public void Show(StackPlan plan)
    {
        if (plan.Version == _shown)
            return;
        _shown = plan.Version;
        UiLayout.DeleteChildren(_column.Entity);
        Entity picked = plan.Picked;
        _column.Hidden(picked.IsNull);
        if (picked.IsNull)
            return;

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
