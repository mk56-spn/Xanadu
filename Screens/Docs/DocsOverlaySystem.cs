using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Logic.Docs;
using Xanadu.Model.Docs;
using Xanadu.Screens.Shared;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems;

namespace Xanadu.Screens.Docs;

/// <summary>
/// The built-in docs, over whatever screen is up: built once on its own layer,
/// outside every scene, and shown or hidden by <see cref="DocsLogic.Toggle"/>
/// (the game's shortcuts and the shader tool hand it in). Presses are heard as
/// they land and run on this system's update, where hiding the overlay is safe.
/// While they are up no text editor below has the keys: the focused one gives
/// them up as the docs drop and gets them back when they go.
/// </summary>
public sealed class DocsOverlaySystem : BaseSystem, IDisposable
{
    private readonly DocsLogic _logic;
    private readonly DocsLayout _layout = new();
    private readonly UiNode _page;
    private readonly IDisposable _presses;
    private readonly Queue<(DocsEntrance Entrance, int Arg)> _pending = new();
    private readonly ArchetypeQuery _focused;
    private List<Entity> _unfocused = [];

    public DocsOverlaySystem(EntityStore entities)
    {
        _logic = new DocsLogic(DocShelf.Chapters, Close);
        UiNode layer = UiNode.Layer(entities, default, UiLayers.Docs, HostPlatform.Visuals, UiStage.Full);
        _page = layer.Page().Hidden();
        _layout.Build(_page, _logic);
        ScreenBindings.Check(_page.Entity, _logic.Contract, _layout.Name);
        _focused = entities.Query().AllTags(Tags.Get<TextEditorFocused>());
        _presses = UiCommandEvents.OnPressed<DocsEntrance>(entities, (entrance, command, _) => _pending.Enqueue((entrance, command.Arg)));
    }

    public bool IsOpen => !UiLayout.IsHidden(_page.Entity);

    public void Toggle()
    {
        if (IsOpen)
            Close();
        else
            Open();
    }

    public void Open()
    {
        if (IsOpen)
            return;

        _layout.Refresh(_logic);
        UiLayout.SetHidden(_page.Entity, false);
        _layout.DropIn(_page.Entity);
        // At most one editor has the focus, so the list stays tiny.
        _unfocused = [.. _focused.ToEntityList()];
        foreach (Entity editor in _unfocused)
            editor.RemoveTag<TextEditorFocused>();
    }

    /// <summary>Opens the docs on a page, by its index in <see cref="DocsLogic.Pages"/>.</summary>
    public void Open(int page)
    {
        _logic.Do(DocsEntrance.Read, page);
        Open();
    }

    public void Close()
    {
        if (!IsOpen)
            return;

        UiLayout.SetHidden(_page.Entity, true);
        foreach (Entity editor in _unfocused)
        {
            if (!editor.IsNull)
                editor.AddTag<TextEditorFocused>();
        }
        _unfocused = [];
    }

    protected override void OnUpdateGroup()
    {
        while (_pending.TryDequeue(out (DocsEntrance Entrance, int Arg) press))
            _logic.Do(press.Entrance, press.Arg);

        if (IsOpen)
            _layout.Refresh(_logic);
    }

    public void Dispose() => _presses.Dispose();
}
