using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Rendering;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every session's preview PNGs, after the preview ran its frame: an asked shot (<see cref="ShotRequested"/>) picks its
/// picture as soon as it can be had (<see cref="PreviewShot.Start"/>); the host's draw copies it out and writes it;
/// once written, the bar says where (or why not) and the shot lets go of what it held.
/// </summary>
internal sealed class ShotSystem : QuerySystem<SessionEditor, PreviewPlace>
{
    private readonly CanvasRenderer _renderer;

    public ShotSystem(CanvasRenderer renderer)
    {
        _renderer = renderer;
        Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>()).AnyComponents(ComponentTypes.Get<ShotRequested, ShotTaken>());
    }

    protected override void OnUpdate()
    {
        // A shot starting or ending adds and removes its components: the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
            Step(session);
    }

    private void Step(Entity session)
    {
        if (session.TryGetComponent(out ShotTaken taken))
        {
            if (taken.Shot.Status is not { } status)
                return;
            taken.Shot.Dispose();
            session.RemoveComponent<ShotTaken>();
            session.AddComponent(new CompileStatus(status, taken.Shot.Failed ? UiRole.Bad : UiRole.Good));
            return;
        }

        ShotRequested requested = session.GetComponent<ShotRequested>();
        if (session.GetComponent<SessionEditor>().Effect is not { } effect)
        {
            session.RemoveComponent<ShotRequested>();
            return;
        }

        var shot = new PreviewShot(_renderer, effect.Label, requested.Path);
        if (!shot.Start(effect, session.GetComponent<PreviewPlace>().Box, requested.Large))
        {
            shot.Dispose(); // Paused frames are being run: the picture is had next frame.
            return;
        }

        session.RemoveComponent<ShotRequested>();
        session.AddComponent(new ShotTaken(shot));
    }
}
