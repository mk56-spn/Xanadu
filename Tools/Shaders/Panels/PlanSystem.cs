using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// INSPECT and RESOURCES on the tool's session's plan and picked entity (<see cref="PlanPanels"/>), drawn by the IDE's
/// world; watching a resource opens the DATA dock on it.
/// </summary>
internal sealed class PlanSystem : BaseSystem
{
    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;
    private readonly FooterSystem _footer;

    public PlanSystem(EntityStore store, ShaderToolLayout ui, FooterSystem footer, IdeWorld world)
    {
        (_store, _ui, _footer) = (store, ui, footer);
        Panels = new PlanPanels(world.Panels)
        {
            Watched = name => { ui.Show(ToolCommand.Data); footer.Data.Focus(name); },
        };
    }

    /// <summary>What the panels ask is carried out here (<see cref="GameRequests"/> hands it on).</summary>
    public PlanPanels Panels { get; }

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Shown(_store);
        if (session.IsNull)
            return;
        if (PlanPanels.TakeStartOpen())
            _ui.Show(ToolCommand.Resources);
        Panels.Show(session, _footer.Timings);
    }
}
