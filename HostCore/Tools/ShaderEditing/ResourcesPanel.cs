using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The RESOURCES side panel: a Spine world's gauges (<see cref="WorldGauges"/>) and the entity INSPECT picked
/// (<see cref="EntityRows"/>), then every resource of the open
/// stack's plan with its kind and size, then every pass, as
/// rows (<see cref="PlanRows"/>). Pressing a row selects that thing; the inspector shows it. Rows are made again
/// whenever the plan or the selection changes.
/// </summary>
internal sealed class ResourcesPanel : IDisposable
{
    private readonly UiNode _column;
    private UiNode _rows;
    private int _shown = -1;
    private readonly WorldGauges _gauges;
    private readonly EntityRows _entity;

    public ResourcesPanel(UiNode region)
    {
        _column = region.Column().Grow().Pad(UiMetrics.Space.Sm).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        _gauges = new WorldGauges(_column);
        _entity = new EntityRows(_column);
        _column.Add(new Scroll(grow: 1, stretch: true) { new Custom(p => _rows = p.Column().Gap(2).Cross(StackCrossAlignment.Stretch)) });
    }

    public UiNode Node => _column;

    public void Dispose() => _entity.Dispose();

    /// <summary>The plan's rows, made again when it changes, and the running Spine world's gauges and inspected entity (none: hidden).</summary>
    public void Show(StackPlan plan, SpinePreview? spine)
    {
        _gauges.Show(spine?.Gauges);
        _entity.Show(spine);
        if (plan.Version == _shown)
            return;
        _shown = plan.Version;
        UiLayout.DeleteChildren(_rows.Entity);
        if (plan.Shown is null)
        {
            _rows.Text("compiling…", UiType.Small).DimText();
            return;
        }

        foreach (Entity resource in plan.Resources)
            if (!StackGraph.Generated(resource.GetComponent<Name>().Value) && plan.ResourceOf(resource) is { } shape)
                PlanRows.ResourceRow(_rows, resource, $"{resource.GetComponent<Name>().Value}   {PlanRows.Words(shape)}", "Show it in the inspector: who writes it and who reads it", plan.CanWatch(resource));
        _rows.Column().Height(UiMetrics.Space.Xs);
        _rows.Rect(UiRole.EdgeSubtle, size: new Vector2(0, 1)).Stretch();
        _rows.Column().Height(UiMetrics.Space.Xs);
        PlanRows.Heading(_rows, "PASSES");
        foreach (Entity pass in plan.Passes)
        {
            string name = pass.GetComponent<Name>().Value;
            if (StackGraph.Generated(name))
                continue;
            int runs = plan.Runs(pass);
            string label = runs > 1 ? $"{name}   ×{runs}" : name;
            PlanRows.Row(_rows, pass, label, "Show it in the inspector: what it reads and writes");
        }
    }
}
