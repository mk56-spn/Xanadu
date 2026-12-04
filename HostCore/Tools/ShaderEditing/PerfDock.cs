using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Commands on the PERF footer dock.</summary>
internal enum PerfDockCommand { TogglePin, TogglePerPass, PickPass }

/// <summary>
/// The footer PERF dock: per-pass GPU timings, 10 s GPU-rendered lanes (<see cref="PerfLanesView"/>),
/// shader invocations, driver pipeline statistics on hover, and pinned before/after comparison.
/// </summary>
internal sealed class PerfDock : IDisposable
{
    private const float ListWidth = 430;

    /// <summary>From <c>--perf-pin</c>: pins timings once enough samples have arrived (for shots).</summary>
    public static bool StartPin { get; set; }

    /// <summary>From <c>--perf-whole</c>: starts with per-pass timing off, timing only the whole stack.</summary>
    public static bool StartWhole { get; set; }

    /// <summary>Enables silent pipeline-stat capture and invocation counting in the Vulkan layers before device creation.</summary>
    public static void EnableNative()
    {
        if (Environment.GetEnvironmentVariable("XANADU_GPU_STATS") is null)
            Environment.SetEnvironmentVariable("XANADU_GPU_STATS", "ide");
        if (Environment.GetEnvironmentVariable("XANADU_GPU_COUNTS") is null)
            Environment.SetEnvironmentVariable("XANADU_GPU_COUNTS", "1");
    }

    private readonly UiNode _root, _summary, _perPassButton, _pinButton, _lanesSlot;
    private UiNode _list;
    private readonly UiNode _none;
    private readonly List<PassRow> _rows = [];
    private readonly PerfLanesView _lanes;
    private readonly IDisposable _presses;

    private PerfDockCommand? _pendingCommand;
    private string? _pendingPass;
    private double _nextListRefresh, _nextOverlayRefresh;
    private string _lastListSignature = "";

    public PerfDock(EntityStore entities, CanvasRenderer renderer, Handle canvasParent, int zIndex, UiNode footerSlot)
    {
        _root = footerSlot.Column().Grow().Pad(UiMetrics.Space.Xs).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        UiNode header = _root.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Stretch();
        header.Text("PERF", UiType.Small).DimText();
        _summary = header.Text("waiting for GPU timings…", UiType.Small).DimText().Grow();
        _perPassButton = header.Button("PER PASS", UiType.Small).Height(PlanRows.RowHeight).Secondary().Chosen(true)
            .Tooltip("Time every pass (on) or only the whole stack (off): per-pass timestamps and invocation counts slow the GPU, so off shows what the stack costs in the game")
            .With(UiCommand.Of(PerfDockCommand.TogglePerPass));
        _pinButton = header.Button("PIN", UiType.Small).Height(PlanRows.RowHeight).Secondary()
            .Tooltip("Pin current per-pass timings to compare edits (green = faster, red = slower)")
            .With(UiCommand.Of(PerfDockCommand.TogglePin));

        UiNode body = _root.Row().Grow().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Stretch);
        UiNode listCol = body.Column().Width(ListWidth).Cross(StackCrossAlignment.Stretch);
        listCol.Add(new Scroll(grow: 1, stretch: true) { new Custom(p => _list = p.Column().Gap(2).Cross(StackCrossAlignment.Stretch)) });
        _none = _list.Text("No GPU timings yet (requires Vulkan timing layer).", UiType.Small).DimText();
        _lanesSlot = body.Column().Grow().Cross(StackCrossAlignment.Stretch);

        _lanes = new PerfLanesView(renderer, canvasParent, zIndex);

        _presses = UiCommandEvents.OnPressed<PerfDockCommand>(entities, (cmd, _, btn) =>
        {
            _pendingCommand = cmd;
            if (cmd == PerfDockCommand.PickPass && btn.TryGetComponent(out Name name))
                _pendingPass = name.Value;
        });
    }

    public void Update(Entity session, PerfTracker perf, bool open, float time)
    {
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        perf.PollStats();
        if (time >= _nextOverlayRefresh)
        {
            _nextOverlayRefresh = time + 0.25f;
            session.EmitSignal(new PerfNotes(perf));
            session.GetComponent<GraphBoard>().Value.ApplyPerf(perf);
        }
        if (StartWhole)
        {
            StartWhole = false;
            _pendingCommand ??= PerfDockCommand.TogglePerPass;
        }
        if (StartPin && perf.Samples >= 15)
        {
            StartPin = false;
            perf.Pin();
        }

        if (_pendingCommand is { } cmd)
        {
            _pendingCommand = null;
            if (cmd == PerfDockCommand.TogglePin)
            {
                if (perf.Pinned) perf.Unpin();
                else perf.Pin();
                _lastListSignature = "";
            }
            else if (cmd == PerfDockCommand.TogglePerPass)
            {
                perf.SetPerPass(!perf.PerPass);
                _perPassButton.Chosen(perf.PerPass);
                _lastListSignature = "";
            }
            else if (cmd == PerfDockCommand.PickPass && _pendingPass is { } passName)
            {
                Entity found = plan.Named(passName);
                if (!found.IsNull)
                    plan.Pick(found);
                _pendingPass = null;
            }
        }

        _lanes.Show(open);
        if (!open)
            return;

        List<PerfTracker.PassPerf> passes = perf.Snapshot();
        string clockText = perf.MeanMHz > 0 ? $" · {perf.MeanMHz:0} MHz" : "";
        string modeText = perf.PerPass ? "" : " · per-pass timing off";
        string pinText = perf.TotalDeltaMs is { } td ? $" · vs pinned: {(td >= 0 ? "+" : "")}{td:0.000} ms" : "";
        _summary.SetText(passes.Count == 0
            ? (GpuTimes.Enabled ? "waiting for stack frames…" : "GPU timing layer inactive")
            : $"{perf.TotalMs:0.000} ms total{clockText}{modeText}{pinText}");
        _pinButton.SetText(perf.Pinned ? "UNPIN" : "PIN");
        _pinButton.Chosen(perf.Pinned);

        string? pickedName = plan.Picked is { IsNull: false } picked ? picked.GetComponent<Name>().Value : null;
        int selectedIndex = pickedName is null ? -1 : passes.FindIndex(p => p.Name == pickedName);

        Rect2 lanesArea = UiLayout.Box(_lanesSlot.Entity);
        _lanes.Update(passes, perf.FrameHead, selectedIndex, lanesArea);

        if (time < _nextListRefresh && _lastListSignature.Length > 0)
            return;
        _nextListRefresh = time + 0.25f;

        string sig = string.Join("|", passes.Select(p => $"{p.Name}:{p.SmoothedMs:0.000}:{p.Fragments}:{p.Threads}:{p.Stats.Count}"))
            + "#" + pickedName + "#" + perf.Pinned;
        if (sig == _lastListSignature)
            return;
        _lastListSignature = sig;

        ShowList(passes, perf, pickedName);
    }

    /// <summary>
    /// The pass rows, a pool updated in place: rows made again on every change in the timings flickered for a frame or
    /// two. Rows past the passes shown are hidden, never deleted.
    /// </summary>
    private void ShowList(List<PerfTracker.PassPerf> passes, PerfTracker perf, string? pickedName)
    {
        _none.SetText(GpuTimes.Enabled ? "No passes timed yet for this stack." : "GPU timing layer is not loaded.").Hidden(passes.Count > 0);
        for (int i = 0; i < Math.Max(passes.Count, _rows.Count); i++)
        {
            if (i >= passes.Count)
            {
                _rows[i].Row.Hidden();
                continue;
            }

            PerfTracker.PassPerf pass = passes[i];
            string timing = PerfTracker.FormatTiming(pass.SmoothedMs, 0, perf.DeltaMs(pass.Name));
            string inv = PerfTracker.FormatInvocations(pass.Fragments, pass.Threads);
            if (i == _rows.Count)
                _rows.Add(new PassRow(_list, i));
            _rows[i].Show(pass.Name, inv.Length > 0 ? $"{pass.Name,-16} {timing} · {inv}" : $"{pass.Name,-16} {timing}",
                PerfTracker.FormatStats(pass.Stats), pass.Name == pickedName);
        }
    }

    /// <summary>One pass's row: its lane's colour, then a button naming the pass and its timing that picks it.</summary>
    private sealed class PassRow
    {
        public readonly UiNode Row;
        private readonly UiNode _button;
        private string _name = "", _tip = "";
        private bool? _picked;

        public PassRow(UiNode list, int index)
        {
            Row = list.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center).Stretch();
            Row.Column().Size(6, PlanRows.RowHeight - 6).Fill(PerfLanesView.ColourOf(index));
            _button = Row.Button("", UiType.Small).Align(TextAlign.Left).Height(PlanRows.RowHeight).Grow().Quiet()
                .With(UiCommand.Of(PerfDockCommand.PickPass));
        }

        public void Show(string name, string label, string tip, bool picked)
        {
            Row.Hidden(false);
            _button.SetText(label);
            if (name != _name)
            {
                _name = name;
                _button.With(new Name(name));
            }
            if (tip != _tip)
            {
                _tip = tip;
                _button.Tooltip(tip);
            }
            if (picked != _picked)
            {
                _picked = picked;
                _button.Chosen(picked);
            }
        }
    }

    public void Dispose()
    {
        _presses.Dispose();
        _lanes.Dispose();
    }
}
