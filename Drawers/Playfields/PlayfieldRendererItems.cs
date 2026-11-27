using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Systems.Canvas;
using static Xanadu.Model.Playfields.PlayfieldMetrics;

namespace Xanadu.Drawers.Playfields;

/// <summary>What drawing a frame's items needs, the same for the editor and play.</summary>
/// <param name="Editor">The editor's view, which draws selection (<paramref name="IsSelected"/>, <paramref name="SelectedNote"/>).</param>
/// <param name="Fighter">The character played as, whose keys colour the taps.</param>
public readonly record struct PlayfieldItemFrame(
    PlayfieldView View,
    Playfield Playfield,
    Playhead Playhead,
    float Seconds,
    bool Editor,
    Func<Entity, bool>? IsSelected = null,
    Entity SelectedNote = default,
    Fighter Fighter = Fighter.Lancer);

/// <summary>
/// Draws the floor, every note and the effects hits leave, then the player:
/// one order for the editor and play. Notes draw latest first, so the next one
/// due is on top.
/// </summary>
public static partial class PlayfieldRenderer
{
    private static readonly List<(long TimeMs, int Id)> NoteOrder = [];

    public static void DrawItems(
        IRectCanvas canvas,
        Handle rid,
        EntityStore entities,
        in PlayfieldItemFrame frame,
        Action? drawWedge)
    {
        DrawFloor(canvas, rid, frame.View, frame.Playfield);
        DrawDecos(canvas, rid, entities, frame);
        // Chords and the dashes sliding down them only show in the editor for now: play times them on the timing bar.
        if (frame.Editor)
            DrawChords(canvas, rid, entities, frame.View, frame.Playfield, frame.Playhead.ShownMs);
        DrawDrafts(canvas, rid, entities, frame);
        DrawDashStops(canvas, rid, entities, frame);
        DrawTeleporters(canvas, rid, entities, frame);
        DrawCells(canvas, rid, entities, frame);
        DrawSaws(canvas, rid, entities, frame);
        DrawPads(canvas, rid, entities, frame);

        NoteOrder.Clear();
        entities.Query<Note>().EachEntity(new CollectNotes(NoteOrder));
        NoteOrder.Sort(static (a, b) => b.TimeMs.CompareTo(a.TimeMs));
        NoteCopies notes = NoteCopies.For(rid, "notes");
        foreach ((_, int id) in NoteOrder)
            DrawNoteItem(canvas, rid, notes, entities.GetEntityById(id), frame);
        notes.Draw(canvas, rid, FieldRect(frame.View, frame.Playfield));
        DrawNoteOutlines(canvas, rid);

        Rect2 field = FieldRect(frame.View, frame.Playfield);
        entities.Query<NotePop>().EachEntity(new DrawPops(canvas, rid, entities, field));

        drawWedge?.Invoke();
    }

    private static void DrawNoteItem(IRectCanvas canvas, Handle rid, NoteCopies notes, Entity entity, in PlayfieldItemFrame frame)
    {
        if (entity.GetComponent<Note>().IsOrb)
        {
            DrawOrbNote(canvas, rid, entity, frame);
            return;
        }

        // An entrance is the rift: a marker in the editor, drawn by DrawEntrance in play.
        if (entity.GetComponent<Note>() is { IsEntrance: true } entrance)
        {
            if (frame.Editor)
                DrawEntranceMarker(canvas, rid, entrance, frame.View, frame.Playhead, !frame.SelectedNote.IsNull && frame.SelectedNote.Id == entity.Id);
            return;
        }

        if (frame.Editor || !entity.GetComponent<Note>().IsDash)
            DrawNote(notes, entity, frame.View, frame.Playhead, frame.SelectedNote, frame.Fighter);
    }

    private readonly struct DrawPops(IRectCanvas canvas, Handle rid, EntityStore store, Rect2 field) : IEachEntity<NotePop>
    {
        public void Execute(ref NotePop pop, int id) => DrawNotePop(canvas, rid, store.GetEntityById(id), field);
    }

    /// <summary>Every note's time and id, to sort into draw order.</summary>
    private readonly struct CollectNotes(List<(long TimeMs, int Id)> into) : IEachEntity<Note>
    {
        public void Execute(ref Note note, int id) => into.Add((note.TimeMs, id));
    }

    /// <summary>The rework's one fixed floor: a band across the field from <see cref="PlayRules.FloorY"/> to its bottom edge.</summary>
    public static void DrawFloor(IRectCanvas canvas, Handle rid, PlayfieldView view, Playfield playfield)
    {
        Vector2 top = view.PlayfieldToScreen(new Vector2(0, PlayRules.FloorY(playfield)));
        Vector2 bottom = view.PlayfieldToScreen(new Vector2(playfield.Width, playfield.Height));
        canvas.DrawRect(rid, new Rect2(top, bottom - top), PlayfieldColors.FloorColor);
        canvas.DrawLine(rid, top, new Vector2(bottom.X, top.Y), PlayfieldColors.FloorEdgeColor, 2f);
    }
}
