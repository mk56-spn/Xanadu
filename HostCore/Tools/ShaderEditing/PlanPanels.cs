using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The IDE's views of the open stack's plan: the RESOURCES side panel and the INSPECTOR, with the selection shared
/// with the code. A press on any plan row (<see cref="PlanCommand.Pick"/>) is heard while the UI's systems run and
/// selects its <see cref="Subject"/> on the next <see cref="Show"/>, so the rows are never remade under the press that
/// hit them, and puts the caret on its declaration; a click on the GRAPH board's box does the same, and the caret moving
/// into a pass or resource's declaration selects it. The board lights whatever is selected.
/// </summary>
internal sealed class PlanPanels : IDisposable
{
    private readonly ResourcesPanel _resources;
    private readonly PlanInspector _inspector;
    private readonly IDisposable _presses;
    private Entity? _asked;
    private string? _caret;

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

    /// <summary>Selects what was pressed or what the caret went into, then shows <paramref name="code"/>'s plan in both views.</summary>
    public void Show(ShaderCodeEditor code)
    {
        StackPlan plan = code.Plan;
        if (StartPick is { } name && plan.Shown is not null)
        {
            StartPick = null;
            _asked = plan.Named(name);
        }
        if (code.Board.TakePick(out string? boxed))
            _asked = boxed is null ? default : plan.Named(boxed);
        if (_asked is { } asked)
        {
            _asked = null;
            if (asked.IsNull)
                plan.Pick(default);
            else if (asked.Parent == plan.Root)
            {
                plan.Pick(asked);
                code.ShowDeclaration(asked.GetComponent<Name>().Value);
            }
        }
        else if (plan.Shown is not null && code.CaretDeclaration is var at && at != _caret)
        {
            _caret = at;
            if (at is not null && plan.Named(at) is { IsNull: false } thing && !thing.Tags.Has<Selected>())
                plan.Pick(thing);
        }
        _resources.Show(plan);
        _inspector.Show(plan);
        code.Board.Light(plan.Picked is { IsNull: false } picked ? picked.GetComponent<Name>().Value : null);
    }

    public void Dispose() => _presses.Dispose();
}
