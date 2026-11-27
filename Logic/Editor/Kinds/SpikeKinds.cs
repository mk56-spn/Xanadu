using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Levels;

namespace Xanadu.Logic.Editor.Kinds;

/// <summary>Spikes: untimed grid cells, picked by their cell, moved by their top-left corner, pasted by offset.</summary>
public sealed class SpikeItemKind : ItemKind<Spike, CellDocument>
{
    public override string Name => "spike";

    public override Vector2 Position(Entity entity) => Get(entity).Position;

    public override void SetPosition(Entity entity, Vector2 position) => Ref(entity).Position = position;

    public override Rect2 Hull(Entity entity) => new(Get(entity).Position, Get(entity).Size);

    public override bool Hit(Entity entity, Vector2 point, long playheadMs) => Hull(entity).HasPoint(point);

    public override bool InMarquee(Entity entity, Rect2 screen, PlayfieldView view, Playfield playfield, long playheadMs) =>
        screen.HasPoint(view.PlayfieldToScreen(Get(entity).Position + Get(entity).Size / 2f));

    protected override int Compare(in Spike a, in Spike b)
    {
        int x = a.Position.X.CompareTo(b.Position.X);
        return x != 0 ? x : a.Position.Y.CompareTo(b.Position.Y);
    }

    protected override Spike? Pasted(Spike value, Vector2 offset, long timeMs, Playfield playfield, EntityStore entities) =>
        value with { Position = value.Position + offset };

    protected override List<CellDocument> List(LevelDocument level) => level.Spikes;

    protected override CellDocument ToDocument(in Spike value) => CellDocument.From(value.Position, value.Size);

    protected override Spike FromDocument(CellDocument cell) => cell.ToSpike();
}
