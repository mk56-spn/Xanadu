using System;
using System.Numerics;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Screens.Settings;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;

namespace Xanadu.Tools.LevelEditor;

/// <summary>Buttons and actions in the level editor shell.</summary>
internal enum LevelEditorCommand
{
    Play,
    Stop,
    Reset,
    Fullscreen,
}

/// <summary>
/// The level editor's frame on the shared editor <see cref="Shell"/> (same shell as Tools/Shaders):
/// header with title, song name and run controls; left tool strip; empty centre 16:9 viewport where
/// the chosen Spine stack runs when playing; right inspector panel (empty for now); and bottom footer
/// with transport bar (Play / Stop), clock, and empty timeline well.
/// </summary>
internal sealed class LevelEditorLayout
{
    private const float FooterHeight = EditorFooterHeight.Level;
    private const float RightWidth = EditorShellMetrics.RightPanelWidth;

    public Shell Shell { get; }
    public UiNode Viewport { get; private set; }
    public UiNode ViewportHint { get; private set; }
    public UiNode StatusText { get; private set; }
    public UiNode ClockText { get; private set; }
    public UiNode PlayButton { get; private set; }
    public UiNode StopButton { get; private set; }
    public UiNode HeaderPlayButton { get; private set; }
    public UiNode FullscreenButton { get; private set; }

    private readonly string _stackName;

    public LevelEditorLayout(EntityStore entities, string songLabel, string stackName)
    {
        _stackName = stackName;
        UiNode ui = UiNode.Layer(entities, default, UiLayers.Base, null, UiStage.Full).Theme(UiThemes.Tools);
        ui.Add(Shell = new Shell(right: RightWidth, footer: FooterHeight)
        {
            Page = true,
            Header = new Row(grow: 1, gap: UiMetrics.Space.Md, cross: StackCrossAlignment.Center)
            {
                new Custom(p => p.Text("LEVEL EDITOR", UiType.Label, align: TextAlign.Left).AccentText().Width(130)),
                new Custom(p => p.Text("Untitled", UiType.Small, align: TextAlign.Left).DimText().Width(70)),
                new Custom(p => p.Text(songLabel, UiType.Small, align: TextAlign.Left).DimText(), grow: 1),
                new Custom(p => HeaderPlayButton = p.Button("PLAY", UiType.Small).Primary()
                    .With(UiCommand.Of(LevelEditorCommand.Play))
                    .Tooltip($"Play {stackName} (Space / F5)")),
                new Custom(p => p.Button("STOP", UiType.Small).Secondary()
                    .With(UiCommand.Of(LevelEditorCommand.Stop))
                    .Tooltip("Stop playback and return to the editor (Esc)")),
                new Custom(p => p.Button("RESET", UiType.Small).Secondary()
                    .With(UiCommand.Of(LevelEditorCommand.Reset))
                    .Tooltip($"Restart {stackName} from the beginning")),
                new Custom(p => FullscreenButton = p.Button("FULL", UiType.Small).Secondary()
                    .With(UiCommand.Of(LevelEditorCommand.Fullscreen))
                    .Tooltip("Toggle fullscreen gameplay viewport (F5)")),
                new Custom(p => p.Button("LOOK", UiType.Small).Secondary()
                    .With(UiCommand.Of(LookCommand.Toggle))
                    .Tooltip("Theme and palette settings")),
            },
            Strip = new Column(gap: EditorShellMetrics.StripDockPad)
            {
                new Custom(p => p.Button("ED", UiType.Small).Secondary().Chosen(true)
                    .Size(EditorShellMetrics.StripButtonWidth, EditorShellMetrics.StripButtonHeight)
                    .Tooltip("Level editor (tools coming next)")),
            },
            Centre = new Column(width: 0, grow: 1, stretch: true, gap: UiMetrics.Space.Xs, pad: UiMetrics.Space.Sm, cross: StackCrossAlignment.Stretch)
            {
                new Custom(p =>
                {
                    UiNode frame = p.Row().Grow().Main(StackMainAlignment.Center).Cross(StackCrossAlignment.Center);
                    Viewport = frame.Column()
                        .Size(960, 540)
                        .Fill(Palette.Stage)
                        .Main(StackMainAlignment.Center)
                        .Cross(StackCrossAlignment.Center)
                        .With(new PointerAt())
                        .Input();
                    ViewportHint = Viewport.Text($"Empty editor — press PLAY to run {stackName}", UiType.Label).DimText().Fit();
                    return frame;
                }, grow: 1),
                new Row(height: EditorShellMetrics.StatusLineHeight, pad: 4, cross: StackCrossAlignment.Center)
                {
                    new Custom(p => StatusText = p.Text("Ready", UiType.Small, align: TextAlign.Left).DimText(), grow: 1),
                },
            },
            Right = new Column(grow: 1, stretch: true, gap: UiMetrics.Space.Sm, pad: UiMetrics.Space.Sm, cross: StackCrossAlignment.Stretch)
            {
                new Custom(p => p.Text("INSPECTOR", UiType.Small).DimText().Fit()),
                new Custom(p => p.Text("Empty for now", UiType.Small).DimText().Fit()),
            },
            Footer = new Column(grow: 1, stretch: true, gap: UiMetrics.Space.Sm, pad: UiMetrics.Space.Sm, cross: StackCrossAlignment.Stretch)
            {
                new Row(height: 40, gap: UiMetrics.Space.Sm, main: StackMainAlignment.Center, cross: StackCrossAlignment.Center)
                {
                    new Custom(p => PlayButton = p.Button("▶ PLAY", UiType.Label).Primary()
                        .Size(124, 36)
                        .With(UiCommand.Of(LevelEditorCommand.Play))
                        .Tooltip($"Play {stackName} from the editor")),
                    new Custom(p => StopButton = p.Button("■ STOP", UiType.Label).Secondary()
                        .Size(96, 36)
                        .With(UiCommand.Of(LevelEditorCommand.Stop))
                        .Tooltip("Stop playback (Esc)")),
                },
                new Row(grow: 1, gap: UiMetrics.Space.Md, cross: StackCrossAlignment.Center)
                {
                    new Custom(p =>
                    {
                        UiNode clock = p.Row().Size(248, 36).Fill(Palette.SurfaceInset)
                            .Main(StackMainAlignment.Center).Cross(StackCrossAlignment.Center);
                        ClockText = clock.Text("00:00.000", UiType.Body, align: TextAlign.Center).DimText().Size(232, 28);
                        return clock;
                    }),
                    new Custom(p => p.Row().Grow().Height(96).Fill(Palette.SurfaceDeep)
                        .Main(StackMainAlignment.Center).Cross(StackCrossAlignment.Center)
                        .Text("Timeline", UiType.Small).DimText().Fit(), grow: 1),
                },
            },
        });
    }

    /// <summary>Keeps the centre viewport at 16:9 inside whatever space the shell gives it.</summary>
    public void FitViewport(Vector2 centre)
    {
        float availW = MathF.Max(160f, centre.X - UiMetrics.Space.Sm * 2f);
        float availH = MathF.Max(90f, centre.Y - EditorShellMetrics.StatusLineHeight - UiMetrics.Space.Sm * 2f - UiMetrics.Space.Xs);
        float w = MathF.Min(availW, availH * 16f / 9f);
        float h = w * 9f / 16f;
        Viewport.Size(MathF.Floor(w), MathF.Floor(h));
    }

    public void SetPlaying(bool playing, bool fullscreen)
    {
        UiLayout.SetHidden(ViewportHint, playing);
        UiText.Set(StatusText, playing ? $"Playing {_stackName} — press Esc or STOP to return" : "Ready");
        PlayButton.Chosen(playing);
        HeaderPlayButton.Chosen(playing);
        StopButton.Chosen(!playing);
        FullscreenButton.Chosen(fullscreen);
    }

    public void SetClock(float seconds)
    {
        int mins = (int)(seconds / 60f);
        float rem = seconds - mins * 60f;
        UiText.Set(ClockText, $"{mins:00}:{rem:00.000}");
    }
}
