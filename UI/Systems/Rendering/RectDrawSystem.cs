using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// Clears and redraws dirty rectangles into their entity canvas items.
/// Clean rectangles keep their existing canvas commands.
/// </summary>
public sealed class RectDrawSystem : QuerySystem<Laid, Drawable, VisualItem, FillColor>
{
    private readonly IRectCanvas _canvas;

    public RectDrawSystem(IRectCanvas canvas)
    {
        _canvas = canvas;
        Filter.AllTags(Tags.Get<Dirty>());
    }

    protected override void OnUpdate()
    {
        Query.EachEntity(new DrawRects(_canvas, Query.Store, CommandBuffer));
    }

    private readonly record struct DrawRects(IRectCanvas Canvas, EntityStore Store, CommandBuffer Buffer) : IEachEntity<Laid, Drawable, VisualItem, FillColor>
    {
        public void Execute(ref Laid rect, ref Drawable _, ref VisualItem visual, ref FillColor fillColor, int id)
        {
            Entity entity = Store.GetEntityById(id);
            bool hasContainer = entity.TryGetComponent(out UiContainer container);
            bool hasBorder = entity.TryGetComponent(out UiBorder border) &&
                (border.Color.A > 0 || UiPaint.IsPaint(border.Color)) &&
                border.Width > 0;
            bool hasRules = entity.TryGetComponent(out VerticalRules rules) && rules.Count > 0;
            bool hasFill = fillColor.Value.A != 0f || entity.Tags.Has<ButtonVisual>() || entity.HasComponent<UiMaterial>();

            if (rect.Box.Size.X <= 0 || rect.Box.Size.Y <= 0)
            {
                // Auto-sizing containers start at 0 before the GPU lays them out; seed a 2px box so the GPU's
                // followed() stretches their fill and border to the laid size on Frame 0 instead of waiting for readback.
                if (!hasContainer || (!container.AutoWidth && !container.AutoHeight) || (!hasFill && !hasBorder))
                    return;
                rect.Box = new Rect2(
                    rect.Box.Size.X <= 0 ? -1f : rect.Box.Position.X,
                    rect.Box.Size.Y <= 0 ? -1f : rect.Box.Position.Y,
                    rect.Box.Size.X <= 0 ? 2f : rect.Box.Size.X,
                    rect.Box.Size.Y <= 0 ? 2f : rect.Box.Size.Y);
            }

            Canvas.Clear(visual.Value);
            float skew = hasContainer ? container.Skew : 0;
            float chamfer = entity.TryGetComponent(out UiChamfer cut) ? cut.Size : 0;
            // A button's fill takes its hover, press and greyed-out looks on the GPU.
            Color fill = entity.Tags.Has<ButtonVisual>() ? UiPaint.Lit(fillColor.Value) : fillColor.Value;
            // An invisible fill (most text and layout boxes) draws nothing: an empty quad
            // between two glyphs breaks the renderer's batching on the texture change.
            // A material may still paint over a clear fill, and a button's hover shows on one, so those keep it.
            if (!hasFill)
            {
            }
            else if (skew != 0 || chamfer > 0)
            {
                Canvas.DrawPolygon(
                    visual.Value,
                    UiOutline.Points(rect.Box, skew, chamfer),
                    fill);
            }
            else
            {
                Canvas.DrawRect(visual.Value, rect.Box, fill);
            }

            if (hasRules)
            {
                float top = rect.Box.Position.Y + (rect.Box.Size.Y - rules.Height) * 0.5f;
                for (int i = 0; i < rules.Count; i++)
                {
                    float x = rect.Box.Position.X + rules.Offset + i * rules.Step;
                    Canvas.DrawRect(visual.Value, new Rect2(x, top, rules.Width, rules.Height), rules.Color);
                }
            }

            if (hasBorder)
            {
                Vector2[] outline = UiOutline.Points(rect.Box, skew, chamfer);
                Canvas.DrawPolyline(
                    visual.Value,
                    [.. outline, outline[0]],
                    border.Color,
                    border.Width);
            }

            // CanvasItemClear resets the clip flag, so re-apply it after every
            // clear, as Godot's Control does on each NOTIFICATION_DRAW.
            if (hasContainer && container.Clip)
            {
                CanvasServer.Current.SetCustomRect(visual.Value, true, rect.Box);
                CanvasServer.Current.SetClip(visual.Value, true);
            }

            Buffer.RemoveTag<Dirty>(id);
        }
    }
}
