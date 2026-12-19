using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Spine;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Saves a session's <c>pool Buffer</c>s to their shader data files when asked (<see cref="DataSaveRequested"/>): the
/// preview's world asks the GPU for them, and a few frames on, once they are back and written, the bar says what was
/// saved where (or why not).
/// </summary>
internal sealed class DataSaveSystem : QuerySystem<SessionEditor>
{
    public DataSaveSystem() => Filter.AllTags(Tags.Get<ShaderSession>());

    protected override void OnUpdate()
    {
        // The ask is a tag taken off here: the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
            Step(session);
    }

    private static void Step(Entity session)
    {
        if (session.GetComponent<SessionEditor>().Effect?.Spine is not { } spine)
            return;
        if (session.Tags.Has<DataSaveRequested>())
        {
            session.RemoveTag<DataSaveRequested>();
            if (spine.SaveBuffers() == 0)
                session.AddComponent(new CompileStatus("nothing to save: no pool Buffer here names a file", UiRole.Bad));
        }

        IReadOnlyList<SpineBufferSave> saves = spine.TakeBufferSaves();
        if (saves.Count == 0)
            return;
        SpineBufferSave[] failed = [.. saves.Where(s => s.Problem is not null)];
        string status = failed.Length > 0
            ? string.Join(" · ", failed.Select(s => $"{s.Pool} not saved: {s.Problem}"))
            : "saved " + string.Join(", ", saves.Select(s => $"{s.Pool} ({s.Rows} rows) to {s.File}.xsd"));
        session.AddComponent(new CompileStatus(status, failed.Length > 0 ? UiRole.Bad : UiRole.Good));
    }
}
