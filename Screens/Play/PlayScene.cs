using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Logic.Editor;
using Xanadu.Logic.Playfields;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Levels;
using Xanadu.Model.Replays;
using Xanadu.Storage.Settings;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Screens.Play;

/// <summary>Reuses the editor playfield to play a selected level.</summary>
public static class PlayScene
{
    /// <summary>The field size, units, the view would fit whole before <see cref="PlayZoom"/>: every level is drawn at one size, whatever its field.</summary>
    private static readonly Vector2 ViewUnits = new(3000, 1500);

    /// <summary>How far the play view is zoomed in past fitting <see cref="ViewUnits"/>; the camera follows the body across the rest.</summary>
    private const float PlayZoom = 1.6f;

    public static void Build(
        EntityStore entities,
        Entity root,
        LevelEntry entry,
        KeybindSettings keybinds,
        IVisualItemFactory? visuals = null,
        long? startMs = null,
        Replay? replay = null,
        bool record = false,
        bool preview = false)
    {
        LevelDocument document = entry.Document;
        LoadedSong? song = entry.Song;
        Vector2 screen = UiStage.Full.Size;

        // The whole screen (the 1920 x 1080 design stage, scaled to the window)
        // is the view, showing ViewUnits zoomed in by PlayZoom; the camera
        // follows the body across what no longer fits.
        var viewport = new Rect2(Vector2.Zero, screen);
        float scale = PlayZoom * Math.Min(screen.X / ViewUnits.X, screen.Y / ViewUnits.Y);

        float fieldWidth = document.PlayfieldWidth * scale;
        float fieldHeight = document.PlayfieldHeight * scale;
        var origin = new Vector2(
            (screen.X - Math.Min(fieldWidth, viewport.Size.X)) / 2,
            (screen.Y - Math.Min(fieldHeight, viewport.Size.Y)) / 2);
        Vector2 playerSize = Player.ScaledSize(scale);

        Entity playfieldEntity = entities.CreateEntity(
            new LevelInfo(document.Name, song),
            new FilePath(entry.Path),
            new Playfield(document.PlayfieldWidth, document.PlayfieldHeight),
            new Playhead(
                timeMs: 0,
                bpm: song?.Bpm ?? 120,
                offsetMs: song?.OffsetMs ?? 0,
                playing: false),
            new PlayfieldView(origin, scale, screen),
            new PlayfieldMode(PlayfieldKind.Play),
            new Player(playerSize),
            // The curve player puts the square at the first curve note's head on its first frame.
            new Position(new Vector2(
                origin.X + fieldWidth / 2,
                origin.Y + fieldHeight / 2)));

        playfieldEntity.AddComponent(new PlayCamera(viewport));
        playfieldEntity.AddComponent(new BodyPunch());
        if (preview)
            playfieldEntity.AddComponent(new BodyTrace());
        root.AddChild(playfieldEntity);

        LevelDocumentMapper.Apply(entities, playfieldEntity, document, song);
        PlayChart.Load(entities);

        if (startMs is long from)
        {
            ref Playhead playhead = ref playfieldEntity.GetComponent<Playhead>();
            playhead.TimeMs = from;
            playhead.SeekRequestMs = from;
        }

        PlayHudBuilder.Build(
            entities, root, playfieldEntity, screen, document, song, origin, viewport,
            fieldHeight, visuals, startMs ?? 0);
        PlayKeyViewer.Build(entities, root, keybinds, visuals);

        if (replay is not null)
            playfieldEntity.AddComponent(new ReplayPlayer(replay));
        else if (record)
            playfieldEntity.AddComponent(ReplayRecorder.Create());
    }
}
