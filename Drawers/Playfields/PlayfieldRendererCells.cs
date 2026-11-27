using Friflo.Engine.ECS;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Systems.Canvas;
using static Xanadu.Model.Playfields.PlayfieldColors;

namespace Xanadu.Drawers.Playfields;

/// <summary>
/// Blocks (<see cref="Block"/>) and spikes (<see cref="Spike"/>), one grid cell
/// each: their looks are Xifs (<see cref="Blocks.Look"/>, <see cref="Spikes.Look"/>)
/// drawn by the Xif drawer over their cell, the cell's size set on the look
/// first. Selected in the editor, a cell is outlined.
/// </summary>
public static partial class PlayfieldRenderer
{
    public static void DrawCells(IRectCanvas canvas, Handle rid, EntityStore entities, in PlayfieldItemFrame frame)
    {
        int selected = frame.Editor && !frame.SelectedNote.IsNull ? frame.SelectedNote.Id : 0;
        entities.Query<Block>().EachEntity(new BlockDraw(canvas, rid, frame.View, selected));
        entities.Query<Spike>().EachEntity(new SpikeDraw(canvas, rid, frame.View, selected));
    }

    /// <summary>One cell's look over its cell, its half size set on <paramref name="halfName"/>; outlined when selected.</summary>
    private static void DrawCell(IRectCanvas canvas, Handle rid, Xif look, string halfName, Vector2 position, Vector2 size, PlayfieldView view, bool selected)
    {
        float[] half = look.Get<XifShader>()!.Params[halfName];
        half[0] = size.X / 2f;
        half[1] = size.Y / 2f;
        Vector2 centre = view.PlayfieldToScreen(position + size / 2f);
        var placement = new Transform2D(new Vector2(view.Scale, 0f), new Vector2(0f, view.Scale), centre);
        XifDrawer.Shared.DrawNode(canvas, rid, look, placement, view.Scale, XifTint.Faded(1f));
        if (selected)
            canvas.DrawBorder(rid, new Rect2(view.PlayfieldToScreen(position), size * view.Scale).Grow(3f), SelectedNoteColor, 2f);
    }

    private readonly struct BlockDraw(IRectCanvas canvas, Handle rid, PlayfieldView view, int selected) : IEachEntity<Block>
    {
        public void Execute(ref Block block, int id) =>
            DrawCell(canvas, rid, Blocks.Look, "block_half", block.Position, block.Size, view, id == selected);
    }

    private readonly struct SpikeDraw(IRectCanvas canvas, Handle rid, PlayfieldView view, int selected) : IEachEntity<Spike>
    {
        public void Execute(ref Spike spike, int id) =>
            DrawCell(canvas, rid, Spikes.Look, "spike_half", spike.Position, spike.Size, view, id == selected);
    }
}
