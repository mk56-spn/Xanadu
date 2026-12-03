using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>Keeps editor text-field focus in sync with pointer presses.</summary>
public sealed class TextFieldFocusSystem : QuerySystem<Rectangle>
{
    private ArchetypeQuery<Rectangle>? _focused;

    public TextFieldFocusSystem()
    {
        Filter.AllTags(Tags.Get<Pressed>());
    }

    protected override void OnUpdate()
    {
        if (Query.Count == 0)
            return;

        Entity pressed = Query.EachEntity(new FindFirst(Query.Store)).Found;
        if (pressed.IsNull)
            return;

        _focused ??= Query.Store.Query<Rectangle>().AllTags(Tags.Get<TextFieldFocused>());
        Entity focused = _focused.Count > 0 ? _focused.EachEntity(new FindFirst(Query.Store)).Found : default;

        CommandBuffer buffer = CommandBuffer;
        if (pressed.HasComponent<TextField>())
        {
            if (!focused.IsNull && focused.Id != pressed.Id)
                buffer.RemoveTag<TextFieldFocused>(focused.Id);
            buffer.AddTag<TextFieldFocused>(pressed.Id);
            foreach (Entity editor in Query.Store.Query().AllTags(Tags.Get<TextEditorFocused>()).ToEntityList())
                buffer.RemoveTag<TextEditorFocused>(editor.Id);
            return;
        }

        if (!focused.IsNull)
            buffer.RemoveTag<TextFieldFocused>(focused.Id);
    }

    private struct FindFirst(EntityStore store) : IEachEntity<Rectangle>
    {
        public Entity Found;

        public void Execute(ref Rectangle rect, int id)
        {
            if (Found.IsNull)
                Found = store.GetEntityById(id);
        }
    }
}
