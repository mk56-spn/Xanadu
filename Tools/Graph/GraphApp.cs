using System.Linq;
using Xanadu.Core.Theme;
using Xanadu.Host;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Core.Theme.UiMetrics;

namespace Xanadu.Graph;

/// <summary>
/// One chart on the 1920x1080 stage: title, legend, the plot and a note, all ECS UI built from the tree specs.
/// <c>--shot=&lt;png&gt;</c> saves it and quits.
/// </summary>
internal sealed class GraphApp : HostApp
{
    private const float Swatch = 14;

    public GraphApp(GraphSpec spec, string[] args) : base("Xanadu Graph", WindowOptions(args))
    {
        UiNode page = UiNode.Layer(Entities, default, UiLayers.Base, stage: UiStage.Full).Page()
            .Pad(Space.Xxl).Gap(Space.Lg).Backing();
        page.Add(
            new Column(gap: Space.Xs)
            {
                new Label(spec.Title, UiType.Heading, ink: Ink.Accent),
                spec.Subtitle is { } subtitle ? new Label(subtitle, UiType.Body, ink: Ink.Dim) : null,
            },
            spec.Series.Length > 1 ? Legend(spec) : null,
            new Column(grow: 1, main: Main.Center, cross: Cross.Center, stretch: true) { Plot(spec) },
            spec.Note is { } note ? new Label(note, UiType.Small, ink: Ink.Dim) : null);
    }

    private static UiSpec Plot(GraphSpec spec) => spec.Kind switch
    {
        GraphKind.HBar => HBarPlot.Build(spec),
        _ => AxisPlot.Build(spec),
    };

    private static Row Legend(GraphSpec spec) => new(gap: Space.Xl)
    {
        spec.Series.Select((series, i) => new Row(gap: Space.Sm, cross: Cross.Center)
        {
            new Box(size: new Vector2(Swatch), category: i),
            new Label(series.Name, UiType.Small),
        }),
    };

    /// <summary>The design-size window, <c>--shot=png</c> and <c>--shot-frame=n</c>.</summary>
    private static HostWindowOptions WindowOptions(string[] args)
    {
        string? shot = null;
        int frame = 30;
        foreach (string arg in args)
        {
            if (arg.StartsWith("--shot=", StringComparison.Ordinal))
                shot = System.IO.Path.GetFullPath(arg["--shot=".Length..]);
            else if (arg.StartsWith("--shot-frame=", StringComparison.Ordinal))
                frame = int.Parse(arg["--shot-frame=".Length..]);
        }

        return new HostWindowOptions((uint)UiStage.Design1080.X, (uint)UiStage.Design1080.Y, shot, frame);
    }

    protected override void Tick(float delta, float time) { }
}
