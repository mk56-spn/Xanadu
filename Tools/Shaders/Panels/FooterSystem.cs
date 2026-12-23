using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The docks of the shader IDE (tabs of its world's dock, <see cref="ShaderToolLayout.Show"/>): DATA
/// for watched resources, PERF for the stack's GPU timings, OUTPUT for its prints, each reading the tool's session for the
/// world to draw, and carrying out what its panel asks.
/// Also owns the timings PERF reads.
/// </summary>
internal sealed class FooterSystem : BaseSystem, IDisposable
{
    /// <summary>From <c>--perf</c>, <c>--output</c> or <c>--timeline</c>: the dock opened once the first stack shows.</summary>
    public static ToolCommand? StartOpen { get; set; }

    public PerfTracker Timings { get; } = new();
    public DataDock Data { get; }
    private readonly PerfDock _perf;
    private readonly OutputDock _output;
    private readonly IdeTimelineLink _timeline;
    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;

    public FooterSystem(EntityStore store, CanvasRenderer renderer, Handle canvasParent, int zIndex, ShaderToolLayout ui, IdeWorld world)
    {
        (_store, _ui) = (store, ui);
        Data = new DataDock(renderer, canvasParent, zIndex, ui.DataSlot, world.Data);
        _perf = new PerfDock(world.Perf);
        _output = new OutputDock(world.Output);
        _timeline = world.Timeline;
    }

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Shown(_store);
        if (session.IsNull)
            return;
        if (StartOpen is { } start)
        {
            StartOpen = null;
            _ui.Show(start);
        }
        Data.Update(session);
        _perf.Update(session, Timings, Tick.time);
        _output.Update(session, Tick.time);
        if (session.GetComponent<ShaderPreview>().View is EffectPreview { Spine: { Plan: not null } spine })
            _timeline.Source = spine.Timeline;
    }

    /// <summary>Carries out an ask of one of the docks' panels; false for any other.</summary>
    public bool Request(IdeRequest request, Entity session)
    {
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        return Data.Request(request, plan) || _perf.Request(request, plan, Timings) || _output.Request(request, session);
    }

    public void Dispose()
    {
        Data.Dispose();
        Timings.Dispose();
    }
}
