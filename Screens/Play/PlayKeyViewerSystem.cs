using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Model.Ecs.Components;
using Xanadu.Storage.Settings;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Screens.Play;

/// <summary>
/// Lights each key cell (<see cref="BoundKey"/>) while its key is held, and for
/// <see cref="LingerSeconds"/> after, reading the keyboard play reads, so a
/// replay's or autoplay's presses show too. Bright means on.
/// </summary>
public sealed class PlayKeyViewerSystem(KeybindSettings keybinds, IKeyboardState keyboard) : QuerySystem<BoundKey>
{
    private const float LingerSeconds = 0.12f;

    /// <summary>Cells that turned on or off this frame: restyling adds components, so it waits for the loop to end.</summary>
    private readonly List<(int Id, bool Lit)> _flips = [];

    protected override void OnUpdate()
    {
        _flips.Clear();
        Query.EachEntity(new Light(_flips, keybinds, keyboard, Tick.deltaTime));
        foreach ((int id, bool lit) in _flips)
            UiNode.Wrap(Query.Store.GetEntityById(id)).Chosen(lit);
    }

    private readonly record struct Light(List<(int, bool)> Flips, KeybindSettings Keybinds, IKeyboardState Keyboard, float Delta) : IEachEntity<BoundKey>
    {
        public void Execute(ref BoundKey key, int id)
        {
            bool held = Keyboard.IsPressed(Keybinds.Get(key.Action));
            bool wasLit = key.Glow > 0f;
            key.Glow = held ? LingerSeconds : Math.Max(0f, key.Glow - Delta);
            bool lit = key.Glow > 0f;
            if (lit != wasLit)
                Flips.Add((id, lit));
        }
    }
}
