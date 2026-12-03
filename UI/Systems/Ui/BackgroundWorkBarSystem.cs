using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// A small bar along the bottom while the host works behind the scenes (<see cref="IBackgroundWork"/>): what it is on and
/// how far it has got, hidden once the queue is empty. Every exe gets it; nothing waits on it.
/// </summary>
public sealed class BackgroundWorkBarSystem(EntityStore store, IBackgroundWork work) : BaseSystem
{
    private UiNode _bar;
    private Label? _text;
    private Meter? _meter;
    private string _shown = "";
    private bool _hidden = true;

    protected override void OnUpdateGroup()
    {
        (int done, int total) = work.Progress;
        bool idle = done >= total;
        if (idle && _hidden)
            return;
        if (_bar.Entity.IsNull)
            Open();
        if (idle)
        {
            _bar.Hidden();
            _hidden = true;
            return;
        }

        if (_hidden)
        {
            UiLayout.SetHidden(_bar.Entity, false);
            _hidden = false;
        }

        string text = work.Waiting is { } waiting
            ? $"WAITING FOR {waiting} · shaders {done}/{total}"
            : $"Building shaders {done}/{total} · {work.Current}";
        if (text != _shown)
        {
            _shown = text;
            UiText.Set(_text!.Node.Entity, text);
        }
        UiMeters.Set(_meter!.Node.Entity, total == 0 ? 0 : (float)done / total);
    }

    private void Open()
    {
        UiNode layer = UiNode.Layer(store, default, UiLayers.BackgroundWork, null, UiStage.Full);
        var row = new Row(gap: UiMetrics.Space.Sm, pad: UiMetrics.Space.Xs, cross: StackCrossAlignment.Center, tone: Tone.Solid)
        {
            new Spinner(UiMetrics.SpinnerSize),
            (_meter = new Meter(0, width: 160, height: UiMetrics.Space.Xs)),
            (_text = new Label("", UiType.Caption, ink: Ink.Dim, width: 900)),
        };
        _bar = layer.Add(row).Node.Anchor(UiEdge.BottomLeft, UiMetrics.Space.Sm).Hidden();
    }
}
