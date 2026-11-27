using Friflo.Engine.ECS;
using Xanadu.Model.Animation;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Systems.Canvas;
using static Xanadu.Model.Playfields.PlayfieldColors;

namespace Xanadu.Drawers.Playfields;

/// <summary>
/// Saws (<see cref="Saw"/>): each one's look is a Xif (<see cref="Saws.Look"/>:
/// a spinning steel blade over a red glow), drawn by the Xif drawer at its
/// place. Selected in the editor, it is outlined.
/// </summary>
public static partial class PlayfieldRenderer
{
    public static void DrawSaws(IRectCanvas canvas, Handle rid, EntityStore entities, in PlayfieldItemFrame frame)
    {
        int selected = frame.Editor && !frame.SelectedNote.IsNull ? frame.SelectedNote.Id : 0;
        entities.Query<Saw>().EachEntity(new SawDraw(canvas, rid, frame.View, selected));
    }

    private readonly struct SawDraw(IRectCanvas canvas, Handle rid, PlayfieldView view, int selected) : IEachEntity<Saw>
    {
        public void Execute(ref Saw saw, int id)
        {
            Vector2 centre = view.PlayfieldToScreen(saw.Position);
            var placement = new Transform2D(new Vector2(view.Scale, 0f), new Vector2(0f, view.Scale), centre);
            XifDrawer.Shared.DrawNode(canvas, rid, Saws.Look, placement, view.Scale, XifTint.Faded(1f));
            if (id == selected)
                canvas.DrawCircleOutline(rid, centre, Saws.Radius * view.Scale + 4f, SelectedNoteColor, 2f);
        }
    }
}
