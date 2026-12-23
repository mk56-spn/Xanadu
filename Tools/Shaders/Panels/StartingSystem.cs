using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// What the window says while the IDE's own world can't be seen: that it is being compiled, which takes some 20 seconds
/// after its code changed, for how long already, or why it couldn't be. Drawn by the CPU's UI: the GPU's is what is missing.
/// </summary>
internal sealed class StartingSystem : BaseSystem
{
    /// <summary>A start from the cache is over before anyone could read this.</summary>
    private const float Patience = 0.4f;

    private readonly IdeWorld _world;
    private readonly UiNode _page, _title, _detail;
    private float _waited;
    private string _said = "";

    public StartingSystem(EntityStore store, IdeWorld world)
    {
        _world = world;
        _page = UiNode.Layer(store, default, UiLayers.ShaderPicker, null, UiStage.Full).Theme(UiThemes.Tools).Page()
            .Cross(StackCrossAlignment.Center).Hidden();
        _page.Column().Height(460);
        _title = _page.Text("Getting the editor ready", UiType.Heading, UiRole.Text, TextAlign.Center).Size(1200, 44);
        _detail = _page.Text("", UiType.Label, UiRole.TextDim, TextAlign.Center).Size(1600, 32);
    }

    protected override void OnUpdateGroup()
    {
        _waited += Tick.deltaTime;
        string? problem = _world.CompileProblem;
        bool shows = _waited > Patience && (problem is not null || !_world.Compiled);
        _page.Hidden(!shows);
        if (!shows)
            return;
        string says = problem ?? $"Compiling it. This takes about 20 seconds the first time and after its code changes. {(int)_waited} s";
        if (says == _said)
            return;
        _detail.SetText(_said = says);
        if (problem is not null)
            _title.SetText("The editor didn't compile");
    }
}
