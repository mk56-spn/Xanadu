using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The docks of the shader IDE's footer, one shown at a time (<see cref="ShaderToolLayout.ShowFooter"/>): DATA for
/// watched resources, PERF for the stack's GPU timings, OUTPUT for its prints, each reading the tool's session.
/// Also owns the timings PERF reads.
/// </summary>
internal sealed class FooterSystem : BaseSystem, IDisposable
{
    /// <summary>From <c>--perf</c> or <c>--output</c>: the dock opened once the first stack shows.</summary>
    public static ToolCommand? StartOpen { get; set; }

    public PerfTracker Timings { get; } = new();
    public DataDock Data { get; }
    private readonly PerfDock _perf;
    private readonly OutputDock _output;
    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;

    public FooterSystem(EntityStore store, CanvasRenderer renderer, Handle canvasParent, int zIndex, ShaderToolLayout ui)
    {
        (_store, _ui) = (store, ui);
        Data = new DataDock(store, renderer, canvasParent, zIndex, ui.FooterSlot);
        _perf = new PerfDock(store, renderer, canvasParent, zIndex, ui.PerfSlot);
        _output = new OutputDock(store, ui.OutputSlot);
    }

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Shown(_store);
        if (session.IsNull)
            return;
        if (StartOpen is { } start)
        {
            StartOpen = null;
            _ui.ShowFooter(start);
        }
        Data.Update(session, _ui.Open(ToolCommand.Data));
        _perf.Update(session, Timings, _ui.Open(ToolCommand.Perf), Tick.time);
        _output.Update(session, _ui.Open(ToolCommand.Output), Tick.time);
    }

    public void Dispose()
    {
        Data.Dispose();
        _perf.Dispose();
        _output.Dispose();
        Timings.Dispose();
    }
}
