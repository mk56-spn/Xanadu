using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Storage.Settings;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Screens.Play;

/// <summary>
/// Lights each key cell (<see cref="BoundKey"/>) while its key is held, and for
/// <see cref="LingerSeconds"/> after, reading the keyboard play reads, so a
/// replay's or autoplay's presses show too. Bright means on. When the
/// character played as changes (the play entity's <see cref="Ranger"/> tag),
/// or a new row is built, each caption is rewritten to what its key now does.
/// </summary>
public sealed class PlayKeyViewerSystem(KeybindSettings keybinds, IKeyboardState keyboard) : QuerySystem<BoundKey>
{
    private const float LingerSeconds = 0.12f;

    /// <summary>Cells that turned on or off this frame: restyling adds components, so it waits for the loop to end.</summary>
    private readonly List<(int Id, bool Lit)> _flips = [];

    /// <summary>Captions that no longer say what their key does: rewriting waits for the loop to end too.</summary>
    private readonly List<(int Id, string Text)> _captions = [];

    private ArchetypeQuery? _rangers;

    protected override void OnUpdate()
    {
        _rangers ??= Query.Store.Query().AllTags(Tags.Get<Ranger>());
        Fighter fighter = _rangers.Count > 0 ? Fighter.Ranger : Fighter.Lancer;

        _flips.Clear();
        _captions.Clear();
        Query.EachEntity(new Light(Query.Store, _flips, _captions, keybinds, keyboard, Tick.deltaTime, fighter));
        foreach ((int id, bool lit) in _flips)
            UiNode.Wrap(Query.Store.GetEntityById(id)).Chosen(lit);
        foreach ((int id, string text) in _captions)
            UiNode.Wrap(Query.Store.GetEntityById(id)).SetText(text);
    }

    private readonly record struct Light(
        EntityStore Store,
        List<(int, bool)> Flips,
        List<(int, string)> Captions,
        KeybindSettings Keybinds,
        IKeyboardState Keyboard,
        float Delta,
        Fighter Fighter) : IEachEntity<BoundKey>
    {
        public void Execute(ref BoundKey key, int id)
        {
            // The cell's second label says what the key does.
            Entity caption = Store.GetEntityById(id).ChildEntities[1];
            string does = PlayKeyViewer.Does(key.Action, Fighter);
            if (caption.GetComponent<Text>().Value != does)
                Captions.Add((caption.Id, does));

            bool held = Keyboard.IsPressed(Keybinds.Get(key.Action));
            bool wasLit = key.Glow > 0f;
            key.Glow = held ? LingerSeconds : Math.Max(0f, key.Glow - Delta);
            bool lit = key.Glow > 0f;
            if (lit != wasLit)
                Flips.Add((id, lit));
        }
    }
}
