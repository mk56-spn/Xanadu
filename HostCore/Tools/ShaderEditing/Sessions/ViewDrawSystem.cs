using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every session's views of the code, after its editor ran: completion and the hover box follow the text and the
/// pointer, and the popups and the tab strips draw what this frame opened.
/// </summary>
internal sealed class ViewDrawSystem : QuerySystem<SessionEditor>
{
    public ViewDrawSystem() => Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>());

    protected override void OnUpdate()
    {
        // The strips restyle their tabs, structural changes (tags): the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
        {
            if (session.GetComponent<SessionEditor>().Code is not { } code)
                continue;
            List<EditorGroup> views = CodeViews.Of(session);
            foreach (EditorGroup view in views)
            {
                view.FollowPopups(code.Library, Tick.deltaTime);
                view.Draw(splits: views.Count < CodeViews.Most);
            }
        }
    }
}
