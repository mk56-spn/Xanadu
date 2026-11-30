using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The IDE's views of the open stack's plan: the RESOURCES side panel and the INSPECTOR. A press on any plan row
/// (<see cref="PlanCommand.Pick"/>) is heard while the UI's systems run and selects its <see cref="Subject"/> on the
/// next <see cref="Show"/>, so the rows are never remade under the press that hit them.
/// </summary>
internal sealed class PlanPanels : IDisposable
{
    private readonly ResourcesPanel _resources;
    private readonly PlanInspector _inspector;
    private readonly IDisposable _presses;
    private Entity? _asked;

    /// <summary>From <c>--resources[=name]</c>: the panel starts open, and the thing of that name (if any) selected once planned.</summary>
    public static bool StartOpen { get; set; }
    public static string? StartPick { get; set; }

    /// <summary>Whether the panel should open now (true once).</summary>
    public static bool TakeStartOpen()
    {
        bool open = StartOpen;
        StartOpen = false;
        return open;
    }

    public PlanPanels(EntityStore entities, UiNode resourcesRegion, UiNode inspectorSlot)
    {
        _resources = new ResourcesPanel(resourcesRegion);
        _inspector = new PlanInspector(inspectorSlot);
        _presses = UiCommandEvents.OnPressed<PlanCommand>(entities, (_, _, row) =>
        {
            if (row.TryGetComponent(out Subject subject))
                _asked = subject.Target;
        });
    }

    /// <summary>Selects what was pressed, then shows <paramref name="plan"/> in both views.</summary>
    public void Show(StackPlan plan)
    {
        if (StartPick is { } name && plan.Shown is not null)
        {
            StartPick = null;
            _asked = plan.Root.ChildEntities.FirstOrDefault(child => child.GetComponent<Name>().Value == name);
        }
        if (_asked is { } asked)
        {
            _asked = null;
            if (!asked.IsNull && asked.Parent == plan.Root)
                plan.Pick(asked);
        }
        _resources.Show(plan);
        _inspector.Show(plan);
    }

    public void Dispose() => _presses.Dispose();
}
