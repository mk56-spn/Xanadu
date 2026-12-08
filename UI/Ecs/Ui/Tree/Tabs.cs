using System.Collections;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;

namespace Xanadu.Ui.Ecs.Ui.Tree;

/// <summary>
/// Tabs: a strip of buttons, one a name, over the panes in its braces, only the picked pane shown
/// (<see cref="UiTabs"/>, switched by <see cref="Systems.Ui.UiTabSystem"/>). A hidden pane is out of every query, so a
/// system that works only while its pane is up checks the pane's <c>Enabled</c>.
/// <code>
/// new Tabs(["ECS", "GPU"]) { ecsPane, gpuPane }
/// </code>
/// </summary>
public sealed class Tabs(
    IReadOnlyList<string> names,
    int selected = 0,
    float gap = UiMetrics.Space.Sm,
    int type = UiType.Small,
    float grow = 0,
    bool stretch = false,
    Action<UiNode>? style = null)
    : UiSpec(grow: grow, stretch: stretch), IEnumerable
{
    private readonly List<UiSpec> _panes = [];

    public void Add(UiSpec pane) => _panes.Add(pane);

    IEnumerator IEnumerable.GetEnumerator() => _panes.GetEnumerator();

    /// <summary>The pane on show; -1 before it is built.</summary>
    public int Selected => Node.Entity.IsNull ? -1 : Strip.GetComponent<UiTabs>().Selected;

    private Entity Strip => Node.Entity.ChildEntities[0];

    /// <summary>Shows pane <paramref name="index"/>.</summary>
    public void Select(int index) => Strip.GetComponent<UiTabs>().Selected = index;

    protected override UiNode Create(UiNode parent) => parent.Column();

    protected override void Built(UiNode node)
    {
        node.Gap(gap).Cross(StackCrossAlignment.Start);
        style?.Invoke(node);
        UiNode strip = node.Row().Gap(UiModeSwitch.Gap);
        var buttons = new Entity[names.Count];
        for (int i = 0; i < names.Count; i++)
            buttons[i] = strip.Button(names[i], type).Secondary().Entity;

        var bodies = new Entity[_panes.Count];
        for (int i = 0; i < _panes.Count; i++)
            bodies[i] = UiTreeBuild.Add<UiSpec>(node, _panes[i]).Node.Entity;
        UiTabs.Attach(strip.Entity, new UiTabs(buttons, bodies, Vector2.Zero, selected));
    }
}
