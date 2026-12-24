using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>Finding the tool's session (the docs' slots are sessions too) and its editor, and closing the editor so the session builds a fresh one.</summary>
internal static class Session
{
    /// <summary>The tool's session.</summary>
    public static Entity Of(EntityStore store) => store.Query<SessionEditor>().AllTags(Tags.Get<ToolSession>()).EachEntity(new First(store)).Found;

    /// <summary>The tool's session while its panels show: its editor built (so its parts are on it), the docs not over it; else null.</summary>
    public static Entity Shown(EntityStore store) =>
        Of(store) is { IsNull: false } session && session.GetComponent<SessionEditor>().Code is not null && !session.Tags.Has<Covered>() ? session : default;

    /// <summary>The session's editor; null between one being closed and the next built.</summary>
    public static ShaderCodeEditor? Code(EntityStore store) => Of(store) is { IsNull: false } session ? session.GetComponent<SessionEditor>().Code : null;

    /// <summary>The stack the session's editor was built for; null before the first.</summary>
    public static Entity Stack(Entity session) => session.TryGetComponent(out Xanadu.Core.Subject subject) ? subject.Target : default;

    /// <summary>Drops the editor and what it drew: the session builds a fresh one for the open stack next.</summary>
    public static void Close(Entity session)
    {
        session.EmitSignal(new SettleFiles());
        ShaderSessions.Close(session);
    }

    private struct First(EntityStore store) : IEachEntity<SessionEditor>
    {
        public Entity Found;

        public void Execute(ref SessionEditor editor, int id)
        {
            if (Found.IsNull)
                Found = store.GetEntityById(id);
        }
    }
}
