using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Rendering;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every session's preview PNGs, after the preview ran its frame: an asked shot (<see cref="ShotAsked"/>) picks its
/// picture as soon as it can be had (<see cref="PreviewShot.Start"/>); the host's draw copies it out and writes it;
/// once written, the bar says where (or why not) and the shot lets go of what it held.
/// </summary>
internal sealed class ShotSystem : QuerySystem<SessionEditor, PreviewPlace>
{
    private readonly CanvasRenderer _renderer;

    public ShotSystem(CanvasRenderer renderer)
    {
        _renderer = renderer;
        Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>()).AnyComponents(ComponentTypes.Get<ShotAsked, ShotTaken>());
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
            if (taken.Shot.Said is not { } said)
                return;
            taken.Shot.Dispose();
            session.RemoveComponent<ShotTaken>();
            session.AddComponent(new CompileStatus(said, taken.Shot.Failed ? UiRole.Bad : UiRole.Good));
            return;
        }

        ShotAsked asked = session.GetComponent<ShotAsked>();
        if (session.GetComponent<SessionEditor>().Effect is not { } effect)
        {
            session.RemoveComponent<ShotAsked>();
            return;
        }

        var shot = new PreviewShot(_renderer, effect.Label, asked.Path);
        if (!shot.Start(effect, session.GetComponent<PreviewPlace>().Box, asked.Large))
        {
            shot.Dispose(); // Paused frames are being run: the picture is had next frame.
            return;
        }

        session.RemoveComponent<ShotAsked>();
        session.AddComponent(new ShotTaken(shot));
    }
}
