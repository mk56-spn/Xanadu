using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>Generic ECS dropdown open/close, list layout, and option selection.</summary>
public sealed class UiDropdownSystem : QuerySystem<Dropdown>
{

    private readonly EntityStore _entities;
    private readonly ButtonPress _buttonPresses = new();
    private readonly ButtonPress _optionPresses = new();
    private readonly ArchetypeQuery<Dropdown, DropdownShowsPick, Text> _picks;
    private readonly List<(Entity Button, int Value)> _picked = [];
    private readonly List<(Entity Owner, int Value)> _pressed = [];

    /// <summary>Every dropdown's options, hidden ones too: a press can hide the option it lands on.</summary>
    private readonly ArchetypeQuery<Owner, ListIndex> _options;

    public UiDropdownSystem(EntityStore entities)
    {
        _entities = entities;
        Filter.WithoutAnyTags(Tags.Get<UiDisabled>());
        _picks = entities.Query<Dropdown, DropdownShowsPick, Text>();
        _options = entities.Query<Owner, ListIndex>().AllTags(Tags.Get<DropdownItem>()).WithDisabled();
    }

    protected override void OnUpdate()
    {
        CommandBuffer buffer = CommandBuffer;

        // A disabled dropdown must not leave its list floating over the scene.
        foreach (Entity disabled in _entities
                     .Query<Dropdown>()
                     .AllTags(Tags.Get<UiDisabled>())
                     .ToEntityList())
        {
            ref Dropdown closed = ref disabled.GetComponent<Dropdown>();
            if (!closed.Open)
                continue;

            closed.Open = false;
            LayOut(disabled, ref closed, buffer);
        }

        foreach (Entity entity in Query.ToEntityList())
        {
            ref Dropdown dropdown = ref entity.GetComponent<Dropdown>();
            if (_buttonPresses.Started(entity))
            {
                bool open = !dropdown.Open;
                if (open && dropdown.CloseOthers)
                {
                    foreach (Entity other in Query.ToEntityList())
                    {
                        if (other.Id == entity.Id)
                            continue;
                        ref Dropdown otherDropdown = ref other.GetComponent<Dropdown>();
                        otherDropdown.Open = false;
                        LayOut(other, ref otherDropdown, buffer);
                    }
                }

                dropdown.Open = open;
                LayOut(entity, ref dropdown, buffer);
            }
        }

        foreach (Entity entity in Query.ToEntityList())
        {
            ref Dropdown dropdown = ref entity.GetComponent<Dropdown>();
            if (dropdown.Open)
                LayOut(entity, ref dropdown, buffer);
        }

        // Options hide themselves when pressed, and still have to let go of the press.
        _pressed.Clear();
        _options.EachEntity(new CollectPressed(_entities, _optionPresses, _pressed));
        foreach ((Entity owner, int value) in _pressed)
        {
            if (owner.IsNull || !owner.HasComponent<Dropdown>() || owner.Tags.Has<UiDisabled>())
                continue;

            ref Dropdown dropdown = ref owner.GetComponent<Dropdown>();
            dropdown.Selected = value;
            dropdown.Open = false;
            LayOut(owner, ref dropdown, buffer);
            _picked.Add((owner, value));
        }

        // A choice reads its pick, however the pick was made.
        foreach (var (drops, picks, texts, ids) in _picks.Chunks)
        {
            for (int i = 0; i < drops.Length; i++)
            {
                string wanted = picks.Span[i].Text(drops.Span[i].Selected);
                if (texts.Span[i].Value == wanted)
                    continue;
                texts.Span[i].Value = wanted;
                buffer.AddTag<Dirty>(ids.Ids[i]);
            }
        }

        // Listeners run last, once this frame's layout is recorded: a handler may rebuild its panel.
        foreach ((Entity button, int value) in _picked)
        {
            if (!button.IsNull)
                button.EmitSignal(new DropdownPicked(value));
        }

        _picked.Clear();
    }

    private void LayOut(Entity button, ref Dropdown dropdown, CommandBuffer buffer)
    {
        if (dropdown.List.IsNull ||
            !dropdown.List.HasComponent<Rectangle>() ||
            !button.HasComponent<Laid>())
        {
            return;
        }

        ref Position listPosition = ref dropdown.List.GetComponent<Position>();
        ref Rectangle listRectangle = ref dropdown.List.GetComponent<Rectangle>();
        float buttonHeight = button.GetComponent<Laid>().Box.Size.Y;
        Vector2 buttonWorld = UiTransform.WorldPosition(button);
        Vector2 listParentWorld = UiTransform.WorldPosition(
            dropdown.List,
            Vector2.Zero);
        Vector2 size = dropdown.ListSize == Vector2.Zero
            ? listRectangle.Bounds.Size
            : dropdown.ListSize;

        if (!dropdown.Open)
        {
            UiLayout.SetHidden(dropdown.List, buffer, true);
            SetOptionsHidden(button, buffer, true);
            return;
        }

        if (listRectangle.Bounds.Size != size)
        {
            listRectangle.Bounds = new Rect2(-size / 2, size);
            buffer.AddTag<Dirty>(dropdown.List.Id);
        }

        Vector2 listWorld = buttonWorld +
                            new Vector2(0, buttonHeight / 2 + size.Y / 2 + 4);
        listPosition.Value = listWorld - listParentWorld;
        UiLayout.SetHidden(dropdown.List, buffer, false);
        SetOptionsHidden(button, buffer, false);
        buffer.AddTag<Moved>(dropdown.List.Id);
        buffer.AddTag<Dirty>(dropdown.List.Id);

        float top = listWorld.Y - size.Y / 2 + 2;
        List<Entity> options = Options(button);
        options.Sort(static (left, right) => ListIndex.Of(left).CompareTo(ListIndex.Of(right)));

        foreach (Entity option in options)
        {
            float height = option.GetComponent<Laid>().Box.Size.Y;
            ref Position optionPosition = ref option.GetComponent<Position>();
            Vector2 optionParentWorld = UiTransform.WorldPosition(
                option,
                Vector2.Zero);
            optionPosition.Value = new Vector2(
                listWorld.X,
                top + height / 2) - optionParentWorld;
            top += height + 2;
            buffer.AddTag<Moved>(option.Id);
            buffer.AddTag<Dirty>(option.Id);
        }
    }

    private static void SetOptionsHidden(Entity button, CommandBuffer buffer, bool hidden)
    {
        foreach (Entity option in Options(button))
            UiLayout.SetHidden(option, buffer, hidden);
    }

    /// <summary>The button's options: the parts <c>Owner</c>-linked to it that are dropdown items.</summary>
    public static List<Entity> Options(Entity button)
    {
        var options = new List<Entity>();
        foreach (EntityLink<Owner> link in button.GetIncomingLinks<Owner>())
            if (link.Entity.Tags.Has<DropdownItem>())
                options.Add(link.Entity);
        return options;
    }

    /// <summary>The options whose press started this frame: their button and value.</summary>
    private readonly record struct CollectPressed(EntityStore Store, ButtonPress Presses, List<(Entity Owner, int Value)> Into)
        : IEachEntity<Owner, ListIndex>
    {
        public void Execute(ref Owner owner, ref ListIndex index, int id)
        {
            if (Presses.Started(Store.GetEntityById(id)))
                Into.Add((owner.Target, index.Value));
        }
    }
}
