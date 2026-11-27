using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Audio;
using Xanadu.Drawers.Playfields;
using Xanadu.Logic.Particles;
using Xanadu.Logic.Playfields;
using Xanadu.Logic.Replays;
using Xanadu.Model.Ecs.Components;
using Xanadu.Screens.Play;
using Xanadu.Storage.Settings;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Wiring.Groups;

/// <summary>
/// Shared playback and playfield rendering for editor and play scenes. Owns the
/// playfield's layer tree: the field itself, particle bursts, and the HUD edit overlay.
/// </summary>
public sealed class PlayfieldSystemGroup : SystemGroup, IDisposable
{
    private readonly CanvasItemHandle _playfield;
    private readonly CanvasItemHandle _particleCanvas;
    private readonly CanvasItemHandle _hudOverlay;
    private readonly CanvasItemHandle _speedGraph;
    private readonly IParticleEmitter _particles;

    public PlayfieldSystemGroup(
        EntityStore entities,
        IRectCanvas canvas,
        Handle parentCanvas,
        ITrackAudio audio,
        KeybindSettings keybinds,
        IKeyboardState keyboard,
        OffsetSettings offsets,
        IPointerInputSource? pointer = null,
        HudLayoutSettings? hudLayout = null,
        ReplayKeyboard? replayKeyboard = null,
        MapOffsetSettings? mapOffsets = null,
        bool autoPlay = false) : base("Playfield")
    {
        _playfield = new CanvasItemHandle(parentCanvas, 800);

        // Particle bursts: over the field.
        _particleCanvas = new CanvasItemHandle(_playfield.Handle, 0);
        _particles = HostPlatform.Particles is { } server
            ? new CanvasParticleEmitter(_particleCanvas.Handle, server)
            : new SilentParticleEmitter();

        _hudOverlay = new CanvasItemHandle(parentCanvas, 950);
        _speedGraph = new CanvasItemHandle(parentCanvas, 960);

        Add(new PlayfieldPlaybackSystem(audio));
        Add(new PlaySessionSystem(audio));
        Add(new PlaySkipSystem());
        Add(new FighterSwitchSystem(replayKeyboard?.Real ?? keyboard));
        if (mapOffsets is not null)
            Add(new MapOffsetSystem(replayKeyboard?.Real ?? keyboard, mapOffsets, offsets));

        if (replayKeyboard is not null)
        {
            // Before anything that reads the keys, so a replayed press is seen this frame.
            Add(new ReplayRecordSystem(keybinds, replayKeyboard.Real, offsets));
            Add(new ReplayPlaybackSystem(keybinds, replayKeyboard));
            if (autoPlay)
                Add(new AutoPlaySystem(keybinds, replayKeyboard));
        }

        // The square follows the curve notes whose heads were hit; heads are judged like any action note.
        Add(new CurvePlayerSystem());
        Add(new BodyThrustSystem());
        Add(new PlayNoteInputSystem(entities, keybinds, keyboard, offsets));
        // After the hits, so a dash or a grab this frame poses the puppet this frame.
        Add(new Xanadu.Logic.Characters.PuppetSystem());
        Add(new TrailAgeSystem<Thrust>());
        Add(new NotePopSystem());
        Add(new ParticleBurstSystem(_particles));
        Add(new HudLayoutSystem(
            canvas,
            pointer ?? new NullPointerInputSource(),
            keyboard,
            hudLayout ?? new HudLayoutSettings(persist: false),
            _hudOverlay.Handle));
        Add(new PlayScoreSystem());
        Add(new ComboHudSystem());
        Add(new Xanadu.Screens.Play.PlayKeyViewerSystem(keybinds, keyboard));
        Add(new PlayCameraSystem());
        Add(new ShaderPlaySystem());

        Add(new SpeedGraphSystem(keyboard));

        Add(new PlayfieldDrawSystem(entities, canvas, _playfield.Handle));
        Add(new SpeedGraphDrawSystem(canvas, _speedGraph.Handle));
    }

    /// <summary>The playfield layer, which the editor also draws into.</summary>
    public Handle Playfield => _playfield.Handle;

    public void Dispose()
    {
        // The emitter and the child layers hold RIDs under the field, so they go
        // before the field itself.
        (_particles as IDisposable)?.Dispose();
        _particleCanvas.Dispose();
        _playfield.Dispose();
        _hudOverlay.Dispose();
        _speedGraph.Dispose();
    }
}
