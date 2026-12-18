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
    private Entity? _watchAsked;
    private Entity? _runAsked;

    /// <summary>The node the shown cut stopped at, so the pass it stopped in is selected once when it moves.</summary>
    private int? _cutShown;
    private string? _caret;

    /// <summary>From <c>--resources[=name]</c>: the panel starts open, and the thing of that name (if any) selected once planned.</summary>
    public static bool StartOpen { get; set; }
    public static string? StartPick { get; set; }

    /// <summary>From <c>--watch=name</c>: watch that resource once planned and open the DATA dock.</summary>
    public static string? StartWatch { get; set; }

    /// <summary>Raised when a resource is watched so the shell can open the DATA dock.</summary>
    public Action<string>? Watched { get; set; }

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
        _presses = UiCommandEvents.OnPressed<PlanCommand>(entities, (command, _, row) =>
        {
            if (!row.TryGetComponent(out Subject subject))
                return;
            if (command == PlanCommand.Watch)
                _watchAsked = subject.Target;
            else if (command == PlanCommand.RunTo)
                _runAsked = subject.Target;
            else
                _asked = subject.Target;
        });
    }

    /// <summary>Selects what was pressed or what the caret went into, then shows <paramref name="session"/>'s plan in both views.</summary>
    public void Show(Entity session, PerfTracker? perf = null)
    {
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        IPreviewRun? previewRun = session.GetComponent<ShaderPreview>().View.Run;
        StackGraphView board = session.GetComponent<GraphBoard>().Value;
        if (StartWatch is { } watchName && plan.Shown is not null)
        {
            StartWatch = null;
            Entity target = plan.Named(watchName);
            if (!target.IsNull && plan.Watch(target, true))
                Watched?.Invoke(watchName);
        }
        if (StartPick is { } name && plan.Shown is not null)
        {
            StartPick = null;
            _asked = plan.Named(name);
        }
        if (_watchAsked is { } watchTarget)
        {
            _watchAsked = null;
            if (watchTarget.Parent == plan.Root && plan.ToggleWatch(watchTarget))
                Watched?.Invoke(watchTarget.GetComponent<Name>().Value);
        }
        if (_runAsked is { } runTarget)
        {
            _runAsked = null;
            string?[] nodes = ShaderSessions.RunNodes(session);
            if (previewRun is { } run && runTarget.Parent == plan.Root
                && RunNodes.Next(nodes, runTarget.GetComponent<Name>().Value, run.Cut) is var node and >= 0)
                run.RunTo(node);
        }
        // Where a cut stopped is what is selected: the board lights it and the inspector says it.
        if (previewRun?.Cut is var cut && cut != _cutShown)
        {
            _cutShown = cut;
            string?[] nodes = ShaderSessions.RunNodes(session);
            if (cut is { } at && at < nodes.Length && nodes[at] is { } stopped && plan.Named(stopped) is { IsNull: false } thing)
                plan.Pick(thing);
        }
        if (board.TakePick(out string? boxed))
            _asked = boxed is null ? default : plan.Named(boxed);
        if (_asked is { } asked)
        {
            _asked = null;
            if (asked.IsNull)
                plan.Pick(default);
            else if (asked.Parent == plan.Root)
            {
                plan.Pick(asked);
                session.EmitSignal(new GoToDeclaration(asked.GetComponent<Name>().Value));
            }
        }
        else if (plan.Shown is not null && session.GetComponent<CaretOn>().Declaration is var at && at != _caret)
        {
            _caret = at;
            if (at is not null && plan.Named(at) is { IsNull: false } thing && !thing.Tags.Has<Selected>())
                plan.Pick(thing);
        }
        _resources.Show(plan, session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } fx ? fx.Spine : null);
        _inspector.Show(plan, perf);
        board.Light(plan.Picked is { IsNull: false } picked ? picked.GetComponent<Name>().Value : null);
    }

    public void Dispose()
    {
        _presses.Dispose();
        _resources.Dispose();
    }
}
