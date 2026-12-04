using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The RESOURCES panel and the INSPECTOR on the tool's session's plan (<see cref="PlanPanels"/>); watching a resource
/// opens the DATA dock on it.
/// </summary>
internal sealed class PlanSystem : BaseSystem, IDisposable
{
    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;
    private readonly FooterSystem _footer;
    private readonly PlanPanels _panels;

    public PlanSystem(EntityStore store, ShaderToolLayout ui, FooterSystem footer)
    {
        (_store, _ui, _footer) = (store, ui, footer);
        _panels = new PlanPanels(store, ui.ResourcesSlot, ui.InspectorSlot)
        {
            Watched = name => { ui.ShowFooter(ToolCommand.Data); footer.Data.Focus(name); },
        };
    }

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Shown(_store);
        if (session.IsNull)
            return;
        if (PlanPanels.TakeStartOpen())
            _ui.ShowLeft(ToolCommand.Resources);
        _panels.Show(session, _footer.Timings);
    }

    public void Dispose() => _panels.Dispose();
}
