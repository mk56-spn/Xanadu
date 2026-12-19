using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What the host does to every session outside its systems: render their previews, close their editors.</summary>
internal static class ShaderSessions
{
    /// <summary>The previews' own GPU passes, before the canvas draws: every session shown and not covered.</summary>
    public static void Render(EntityStore store, MoonWorks.Graphics.CommandBuffer commands) =>
        store.Query<SessionEditor>().AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>()).Each(new RenderEach(commands));

    /// <summary>
    /// In the draw, after the canvas: every preview PNG whose picture was picked copies it out. True when one did, so the
    /// host waits for the frame and hands it to <see cref="Collect"/>.
    /// </summary>
    public static bool Read(EntityStore store, MoonWorks.Graphics.CommandBuffer commands) =>
        store.Query<ShotTaken>().Each(new RecordEach(commands)).Any;

    /// <summary>The frame <see cref="Read"/> copied from is finished: the PNGs take their pixels.</summary>
    public static void Collect(EntityStore store, bool read)
    {
        if (read)
            store.Query<ShotTaken>().Each(new CollectEach());
    }

    /// <summary>Drops the session's editor and what it drew; its stack link goes too, so its owner builds a fresh one.</summary>
    public static void Close(Entity session)
    {
        if (session.TryGetComponent(out ShotTaken shot))
        {
            shot.Shot.Dispose();
            session.RemoveComponent<ShotTaken>();
        }
        CompareSystem.Drop(session);
        ref SessionEditor editor = ref session.GetComponent<SessionEditor>();
        editor.Code?.Dispose();
        if (!editor.Item.Equals(default(Handle)))
            CanvasServer.Current.Free(editor.Item);
            if (editor.Boxes is { } boxes)
                CanvasServer.Current.Free(boxes);
        editor = default;
        if (session.HasComponent<Xanadu.Core.Subject>())
            session.RemoveComponent<Xanadu.Core.Subject>();
    }

    /// <summary>The last good build's nodes with the tuned values, as run to pass names them (<see cref="RunNodes"/>); none before one.</summary>
    public static string?[] RunNodes(Entity session)
    {
        if (session.GetComponent<LastBuild>().World is { } world)
            return Xanadu.Slang.Spine.SpineGraph.Nodes(world);
        if (session.GetComponent<LastBuild>().Stack is not { } stack)
            return [];
        EditorTuning tuning = session.GetComponent<TunedValues>().Value;
        return ShaderEditing.RunNodes.Of(stack, name => stack.ScheduleValue(name, tuning.Value(name)));
    }

    /// <summary>Closes every session, hidden ones too: the host is shutting down.</summary>
    public static void CloseAll(EntityStore store)
    {
        // Closing deletes UI, a structural change: the sessions (a handful) are listed first.
        foreach (Entity session in store.Query<SessionEditor>().AllTags(Tags.Get<ShaderSession>()).WithDisabled().ToEntityList())
            Close(session);
    }

    private readonly struct RenderEach(MoonWorks.Graphics.CommandBuffer commands) : IEach<SessionEditor>
    {
        public void Execute(ref SessionEditor editor) => editor.Code?.Render(commands);
    }

    private struct RecordEach(MoonWorks.Graphics.CommandBuffer commands) : IEach<ShotTaken>
    {
        public bool Any;

        public void Execute(ref ShotTaken taken)
        {
            if (!taken.Shot.Waiting)
                return;
            taken.Shot.Record(commands);
            Any = true;
        }
    }

    private readonly struct CollectEach : IEach<ShotTaken>
    {
        public void Execute(ref ShotTaken taken) => taken.Shot.Collect();
    }
}
