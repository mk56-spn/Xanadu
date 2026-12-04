using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// After the UI's frame: every session shown and not <see cref="Covered"/> runs its editor, which follows the
/// boxes the GPU laid out, compiles and draws its parts. A hidden slot is left out by the query itself.
/// </summary>
internal sealed class SessionRunSystem : QuerySystem<SessionEditor>
{
    private readonly MoonWorks.Input.Inputs _inputs;

    public SessionRunSystem(MoonWorks.Input.Inputs inputs)
    {
        _inputs = inputs;
        Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>());
    }

    protected override void OnUpdate()
    {
        // An editor's update makes and deletes UI, a structural change: the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
            session.GetComponent<SessionEditor>().Code?.Update(Tick.deltaTime, _inputs);
    }
}
