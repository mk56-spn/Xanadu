using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Levels;
using Xanadu.Model.Playfields;

namespace Xanadu.Logic.Editor.Kinds;

/// <summary>Saws: untimed, placed, moved and picked by their disc, pasted by offset.</summary>
public sealed class SawItemKind : ItemKind<Saw, SawDocument>
{
    private const float Slack = 10f;

    public override string Name => "saw";

    public override Vector2 Position(Entity entity) => Get(entity).Position;

    public override void SetPosition(Entity entity, Vector2 position) => Ref(entity).Position = position;

    public override Rect2 Hull(Entity entity) => new(Get(entity).Position - new Vector2(Saws.Radius), new Vector2(Saws.Radius * 2f));

    public override bool Hit(Entity entity, Vector2 point, long playheadMs) =>
        Vector2.Distance(point, Get(entity).Position) <= Saws.Radius + Slack;

    public override bool InMarquee(Entity entity, Rect2 screen, PlayfieldView view, Playfield playfield, long playheadMs) =>
        screen.HasPoint(view.PlayfieldToScreen(Get(entity).Position));

    protected override int Compare(in Saw a, in Saw b)
    {
        int x = a.Position.X.CompareTo(b.Position.X);
        return x != 0 ? x : a.Position.Y.CompareTo(b.Position.Y);
    }

    protected override Saw? Pasted(Saw value, Vector2 offset, long timeMs, Playfield playfield, EntityStore entities) =>
        value with { Position = value.Position + offset };

    protected override List<SawDocument> List(LevelDocument level) => level.Saws;

    protected override SawDocument ToDocument(in Saw saw) => SawDocument.From(saw);

    protected override Saw FromDocument(SawDocument saw) => saw.ToSaw();
}
