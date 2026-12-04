using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Storage;
using Xanadu.Core.Theme;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The shader tool's editor in every UI node tagged <see cref="ShaderEditorSlot"/>, for UI that can't build it itself
/// (the docs). Told what to edit (<see cref="EditShaderStack"/>), the node becomes a session on that stack's
/// <see cref="FilePath"/>: the editor's parts are nodes inside it (code over its status bar, the preview over its
/// column on the right), and the editor is built once they are laid out, then kept, so a switch costs only the
/// compile. Its files are fresh from the folder each time; nothing is saved (Ctrl+S isn't heard). What the editor
/// draws itself hangs under the node's own canvas item, so it hides, clips and scrolls with it; it draws at screen
/// positions, so that item is shifted back by the node's place.
/// </summary>
internal sealed class SlotSessionSystem : QuerySystem<SessionEditor, FilePath>
{
    private const float Gap = UiMetrics.Space.Md;
    private const float StatusHeight = 32;

    /// <summary>The preview column's width: narrower than the tool's, the code needs the room.</summary>
    private const float SideWidth = 520;

    private readonly CanvasRenderer _renderer;

    public SlotSessionSystem(EntityStore store, CanvasRenderer renderer)
    {
        _renderer = renderer;
        Filter.AllTags(Tags.Get<ShaderSession, ShaderEditorSlot>());
        store.OnTagsChanged += changed =>
        {
            if (changed.AddedTags.Has<ShaderEditorSlot>())
                changed.Entity.AddSignalHandler<EditShaderStack>(signal => Edit(signal.Entity, signal.Event.Path));
        };
    }

    /// <summary>The stack's files, fresh from its folder, in the node's editor (once built), its edits dropped.</summary>
    private static void Edit(Entity node, string path)
    {
        if (!node.Tags.Has<ShaderSession>())
            Make(node);
        node.AddComponent(new FilePath(path));
        node.GetComponent<SessionEditor>().Code?.Replace(path, ShaderStack.Read(GamePaths.Full(path)));
    }

    /// <summary>The editor's parts as nodes in the slot, and its canvas item; the editor waits for their layout.</summary>
    private static void Make(Entity node)
    {
        UiNode row = UiNode.Wrap(node).Row().Cross(StackCrossAlignment.Stretch).Grow();
        UiNode code = row.Column().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Stretch).Grow();
        code.Column().Grow();
        code.Column().Height(StatusHeight);
        row.Column().Width(Gap);
        UiNode side = row.Column().Gap(Gap).Cross(StackCrossAlignment.Stretch).Width(SideWidth);
        side.Column().Height(MathF.Round(SideWidth * 9f / 16f));
        side.Column().Grow();

        Handle item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, node.GetComponent<VisualItem>().Value);
        node.AddComponent(new SessionEditor { Item = item });
        node.AddTag<ShaderSession>();
    }

    /// <summary>The parts <see cref="Make"/> put in the slot, found through the tree: row (code (text, bar), divider, side (preview, under)).</summary>
    private static ShaderEditorSlots Parts(Entity node)
    {
        Entity row = node.ChildEntities[0];
        Entity code = row.ChildEntities[0], side = row.ChildEntities[2];
        UiNode Wrap(Entity entity) => UiNode.Wrap(entity);
        return new ShaderEditorSlots(Wrap(code.ChildEntities[0]), Wrap(code.ChildEntities[1]), Wrap(side.ChildEntities[0]), Wrap(side.ChildEntities[1]),
            Wrap(row.ChildEntities[1]), Files: false);
    }

    protected override void OnUpdate()
    {
        // Building an editor makes UI, a structural change: the slots (a handful) are listed first.
        foreach (Entity node in Query.ToEntityList())
        {
            SessionEditor editor = node.GetComponent<SessionEditor>();
            CanvasServer.Current.SetTransform(editor.Item, new Transform2D(0, -UiTransform.WorldPosition(node)));
            if (editor.Code is not null)
                continue;

            ShaderEditorSlots parts = Parts(node);
            if (!UiLayout.Settled(parts.Code.Entity) || !UiLayout.Settled(parts.Side.Entity))
                continue;
            string path = node.GetComponent<FilePath>().Value;
            EffectPreview? effect = null;
            var code = new ShaderCodeEditor(node, editor.Item, parts, path, ShaderStack.Read(GamePaths.Full(path)),
                under => effect = new EffectPreview(_renderer, under, path));
            node.GetComponent<SessionEditor>() = editor with { Code = code, Effect = effect };
        }
    }
}
