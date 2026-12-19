using Friflo.Engine.ECS;
using Xanadu.Core;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The IDE's views of the open stack's plan and the game's picked entity, INSPECT and RESOURCES, drawn by the IDE's world
/// on the GPU (<c>ide.inspect</c>, <c>ide.resources</c>): this makes their rows (<see cref="IdeResourceRows"/>,
/// <see cref="PlanInspectRows"/>, <see cref="EntityPanel"/>) and carries out what they ask (<see cref="Ask"/>). The
/// selection is shared with the code: a pass or resource picked in either puts the caret on its declaration, a click on
/// the GRAPH board's box picks it too, and the caret moving into a declaration picks that. The board lights the pick.
/// </summary>
internal sealed class PlanPanels(IdePanelRows rows)
{
    /// <summary>Seconds between remaking rows that only show live values (gauges, timings, fields).</summary>
    private const float Refresh = 0.25f;

    private readonly EntityPanel _entity = new();
    private Entity? _asked, _watchAsked, _runAsked;
    private Entity[] _things = [];
    private int _thingsVersion = -1;

    /// <summary>The node the shown cut stopped at, so the pass it stopped in is selected once when it moves.</summary>
    private int? _cutShown;
    private string? _caret;
    private string _inspectShape = "", _resourcesShape = "";
    private float _next;
    private bool _dirty;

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

    /// <summary>
    /// Carries out an ask of INSPECT's or RESOURCES' (<see cref="IdeAsk.PickPlan"/> to <see cref="IdeAsk.SetField"/>, and
    /// <see cref="IdeAsk.PickEntity"/>, which gives a parent while one is waited for); false for any other.
    /// </summary>
    public bool Ask(IdeAsk ask, SpinePreview? spine)
    {
        Entity thing = ask.Key - 1 < _things.Length ? _things[ask.Key - 1] : default;
        _dirty = true;
        switch (ask.Verb)
        {
            case IdeAsk.PickPlan:
                _asked = thing;
                return true;
            case IdeAsk.Watch:
                _watchAsked = thing.IsNull ? null : thing;
                return true;
            case IdeAsk.RunTo:
                _runAsked = thing.IsNull ? null : thing;
                return true;
        }
        return ask.Verb is >= IdeAsk.AddKind and <= IdeAsk.SetField or IdeAsk.PickEntity && spine is not null && _entity.Ask(ask, spine, rows);
    }

    /// <summary>Selects what was asked or what the caret went into, then sends <paramref name="session"/>'s rows to both panels.</summary>
    public void Show(Entity session, PerfTracker? perf = null)
    {
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        IPreviewRun? previewRun = session.GetComponent<ShaderPreview>().View.Run;
        StackGraphView board = session.GetComponent<GraphBoard>().Value;
        SpinePreview? spine = session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } fx ? fx.Spine : null;
        if (plan.Version != _thingsVersion)
            (_things, _thingsVersion, _dirty) = (plan.Shown is null ? [] : IdeResourceRows.Things(plan), plan.Version, true);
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
                Pick(plan, thing);
        }
        if (board.TakePick(out string? boxed))
            _asked = boxed is null ? default : plan.Named(boxed);
        if (_asked is { } asked)
        {
            _asked = null;
            if (asked.IsNull)
                Pick(plan, default);
            else if (asked.Parent == plan.Root)
            {
                Pick(plan, asked);
                session.EmitSignal(new GoToDeclaration(asked.GetComponent<Name>().Value));
            }
        }
        else if (plan.Shown is not null && session.GetComponent<CaretOn>().Declaration is var caretAt && caretAt != _caret)
        {
            _caret = caretAt;
            if (caretAt is not null && plan.Named(caretAt) is { IsNull: false } thing && !thing.Tags.Has<Selected>())
                Pick(plan, thing);
        }
        board.Light(plan.Picked is { IsNull: false } picked ? picked.GetComponent<Name>().Value : null);
        Send(plan, spine, perf);
    }

    private void Pick(StackPlan plan, Entity thing)
    {
        plan.Pick(thing);
        _dirty = true;
    }

    /// <summary>Both panels' rows: made again when anything was asked or picked, and every <see cref="Refresh"/> seconds for live values.</summary>
    private void Send(StackPlan plan, SpinePreview? spine, PerfTracker? perf)
    {
        float time = Environment.TickCount64 / 1000f;
        if (!_dirty && time < _next)
            return;
        (_next, _dirty) = (time + Refresh, false);

        string resourcesShape = $"{plan.Version}|{spine?.Gauges is not null}";
        IdePanelRows.Rows resources = IdeResourceRows.Of(plan, _things, spine?.Gauges, resourcesShape != _resourcesShape, out string title);
        _resourcesShape = resourcesShape;
        rows.ShowResources(resources, title);

        Entity picked = plan.Picked;
        SpineInspection? inspection = spine?.Inspection is { Entity: > 0 } inspected ? inspected : null;
        string shape = $"{plan.Version}|{(picked.IsNull ? "" : picked.GetComponent<Name>().Value)}|{(inspection is null ? "" : EntityPanel.Shape(inspection))}";
        var b = new IdeRowsBuilder(shape != _inspectShape);
        _inspectShape = shape;
        if (inspection is not null)
            _entity.Add(b, inspection, spine!.Plan);
        if (!picked.IsNull && plan.Shown is not null)
            PlanInspectRows.Add(b, plan, picked, _things, perf);

        uint flags = b.Count > 0 ? IdeInspectFlags.Shows : 0;
        uint thingNumber = 0;
        if (!picked.IsNull && plan.Shown is not null)
        {
            thingNumber = PlanInspectRows.NumberOf(picked, _things);
            flags |= plan.ResourceOf(picked) is not null && plan.CanWatch(picked) ? IdeInspectFlags.Watchable : 0;
            flags |= picked.Tags.Has<Watched>() ? IdeInspectFlags.Watched : 0;
            flags |= plan.PassOf(picked) is not null ? IdeInspectFlags.Pass : 0;
        }
        if (inspection is not null)
        {
            flags |= IdeInspectFlags.Entity | (_entity.ParentPick ? IdeInspectFlags.ParentPick : 0);
            flags |= inspection.Picked?.Parent is not null ? IdeInspectFlags.Parent : 0;
            flags |= spine!.Plan is { } spinePlan && Xanadu.Slang.Spine.SpineEdits.In(spinePlan) ? IdeInspectFlags.Editable : 0;
        }
        string head = inspection is not null ? EntityPanel.Title(inspection) : picked.IsNull ? "" : picked.GetComponent<Name>().Value;
        rows.ShowInspect(IdePanelRows.Rows.Of(b), head, flags, thingNumber);
        rows.ShowKinds(inspection is not null ? EntityPanel.Kinds(spine!.Plan, inspection.Picked) : []);
    }
}

/// <summary><c>ide.inspect</c>'s <c>IdeInspect*</c> flags: what INSPECT shows, and so which head buttons it offers.</summary>
internal static class IdeInspectFlags
{
    public const uint Shows = 1, Watchable = 2, Watched = 4, Pass = 8, Entity = 16, Parent = 32, ParentPick = 64, Editable = 128;
}
