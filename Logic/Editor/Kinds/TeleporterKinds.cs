using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Levels;
using Xanadu.Model.Playfields;

namespace Xanadu.Logic.Editor.Kinds;

/// <summary>
/// Teleporters: untimed, picked by either rift, moved and pasted as a pair (the
/// exit keeps its place from the entry). Its position is the entry's.
/// </summary>
public sealed class TeleporterItemKind : ItemKind<Teleporter, TeleporterDocument>
{
    private const float Slack = 10f;

    public override string Name => "teleporter";

    public override Vector2 Position(Entity entity) => Get(entity).Entry;

    public override void SetPosition(Entity entity, Vector2 position)
    {
        ref Teleporter teleporter = ref Ref(entity);
        teleporter.Exit += position - teleporter.Entry;
        teleporter.Entry = position;
    }

    public override Rect2 Hull(Entity entity)
    {
        Teleporter teleporter = Get(entity);
        Vector2 half = Teleporters.Size / 2f;
        Vector2 min = Vector2.Min(teleporter.Entry, teleporter.Exit) - half;
        Vector2 max = Vector2.Max(teleporter.Entry, teleporter.Exit) + half;
        return new Rect2(min, max - min);
    }

    public override bool Hit(Entity entity, Vector2 point, long playheadMs) =>
        Near(Get(entity).Entry, point) || Near(Get(entity).Exit, point);

    private static bool Near(Vector2 centre, Vector2 point)
    {
        Vector2 gap = point - centre;
        return MathF.Abs(gap.X) <= Teleporters.Size.X / 2f + Slack && MathF.Abs(gap.Y) <= Teleporters.Size.Y / 2f + Slack;
    }

    public override bool InMarquee(Entity entity, Rect2 screen, PlayfieldView view, Playfield playfield, long playheadMs) =>
        screen.HasPoint(view.PlayfieldToScreen(Get(entity).Entry));

    protected override int Compare(in Teleporter a, in Teleporter b)
    {
        int x = a.Entry.X.CompareTo(b.Entry.X);
        return x != 0 ? x : a.Entry.Y.CompareTo(b.Entry.Y);
    }

    protected override Teleporter? Pasted(Teleporter value, Vector2 offset, long timeMs, Playfield playfield, EntityStore entities) =>
        value with { Entry = value.Entry + offset, Exit = value.Exit + offset };

    protected override List<TeleporterDocument> List(LevelDocument level) => level.Teleporters;

    protected override TeleporterDocument ToDocument(in Teleporter teleporter) => TeleporterDocument.From(teleporter);

    protected override Teleporter FromDocument(TeleporterDocument teleporter) => teleporter.ToTeleporter();
}
