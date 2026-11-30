using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The docks of the shader IDE's footer, one shown at a time (<see cref="ShaderToolLayout.ShowFooter"/>): DATA for
/// watched resources, PERF for the stack's GPU timings, OUTPUT for its prints. Also owns the timings PERF reads.
/// </summary>
internal sealed class FooterDocks : IDisposable
{
    /// <summary>From <c>--perf</c> or <c>--output</c>: the dock opened once the first stack shows.</summary>
    public static ToolCommand? StartOpen { get; set; }

    public PerfTracker Perf { get; } = new();
    public DataDock Data { get; }
    private readonly PerfDock _perf;
    private readonly OutputDock _output;

    public FooterDocks(EntityStore entities, CanvasRenderer renderer, Handle canvasParent, int zIndex, ShaderToolLayout ui)
    {
        Data = new DataDock(entities, renderer, canvasParent, zIndex, ui.FooterSlot);
        _perf = new PerfDock(entities, renderer, canvasParent, zIndex, ui.PerfSlot);
        _output = new OutputDock(entities, ui.OutputSlot);
    }

    public void Update(ShaderCodeEditor code, ShaderToolLayout ui, float time)
    {
        if (StartOpen is { } start)
        {
            StartOpen = null;
            ui.ShowFooter(start);
        }
        Data.Update(code, ui.Open(ToolCommand.Data));
        _perf.Update(code, Perf, ui.Open(ToolCommand.Perf), time);
        _output.Update(code, ui.Open(ToolCommand.Output), time);
    }

    public void Dispose()
    {
        Data.Dispose();
        _perf.Dispose();
        _output.Dispose();
        Perf.Dispose();
    }
}
