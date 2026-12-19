using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Rendering;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every session's before and after, after its preview ran: while <see cref="CompareShown"/> and its owner has set the
/// saved <see cref="StackFiles"/>, a <see cref="PreviewCompare"/> runs the saved stack beside the edits; turned off (or the
/// editor closed), it is let go, its second build and target with it.
/// </summary>
internal sealed class CompareSystem : QuerySystem<SessionEditor, PreviewPlace>
{
    private readonly CanvasRenderer _renderer;

    public CompareSystem(CanvasRenderer renderer)
    {
        _renderer = renderer;
        Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>());
    }

    protected override void OnUpdate()
    {
        // A compare starting or ending adds and removes its component: the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
            Step(session);
    }

    private void Step(Entity session)
    {
        SessionEditor editor = session.GetComponent<SessionEditor>();
        if (!session.Tags.Has<CompareShown>() || StackFiles.Of(session, FilesState.Saved) is not { } saved || editor is not { Code: { } code, Effect: { } effect })
        {
            Drop(session);
            return;
        }

        if (!session.TryGetComponent(out ComparePreview compare))
        {
            compare = new ComparePreview(new PreviewCompare(session.Store, _renderer, code.PreviewItem, effect.Label));
            session.AddComponent(compare);
        }

        PreviewPlace place = session.GetComponent<PreviewPlace>();
        compare.Value.Update(saved, session.GetComponent<Fixtures>().Value.Requested, code.Version, () => code.Files);
        compare.Value.Follow(place.Box, session.Tags.Has<CompareSwapped>(), code.SquareShown, effect, place.Pointer, code.Tuning,
            code.Camera.Camera(place.Box));
        code.ShowCompareProblem(compare.Value.Problem);
    }

    /// <summary>Lets go of the session's compare, if it has one.</summary>
    public static void Drop(Entity session)
    {
        if (!session.TryGetComponent(out ComparePreview compare))
            return;
        compare.Value.Dispose();
        session.RemoveComponent<ComparePreview>();
        session.GetComponent<SessionEditor>().Code?.ShowCompareProblem(null);
    }
}
