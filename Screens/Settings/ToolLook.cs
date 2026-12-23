using System.Collections.Generic;
using System.Linq;
using Xanadu.Serialisation.Settings;
using Xanadu.Storage.Settings;
using Xanadu.Ui.Ecs.Ui;
using Slot = Xanadu.Ui.Ecs.Ui.UiPaint.Slot;

namespace Xanadu.Screens.Settings;

/// <summary>
/// The tools' look: an interface preset, a code preset and the colours set by hand over them, worn by the tools'
/// theme row (<see cref="UiThemes.Tools"/>), so the shader IDE, the animator and the editor all change at once.
/// Kept on this machine through <see cref="LookSettings"/>; read once per process, on first use.
/// </summary>
public static class ToolLook
{
    private static readonly Dictionary<Slot, Color> Custom = [];
    private static LookSettings? _store;

    /// <summary>The interface preset worn, an index into <see cref="UiThemePresets.Interface"/>.</summary>
    public static int Interface { get; private set; }

    /// <summary>The code preset worn, an index into <see cref="UiThemePresets.Code"/>.</summary>
    public static int Code { get; private set; }

    /// <summary>Whether <paramref name="slot"/> has a colour set by hand.</summary>
    public static bool IsCustom(Slot slot) => Custom.ContainsKey(slot);

    /// <summary>What <paramref name="slot"/> shows now.</summary>
    public static Color Colour(Slot slot) => UiThemeSlots.Get(UiThemes.Default, slot);

    /// <summary>
    /// Reads the saved look and wears it; later calls do nothing. Every tool calls it as it starts. A tool with a look of
    /// its own names the <paramref name="file"/> it keeps it in and the preset it wears until another is picked.
    /// </summary>
    public static void Load(string? file = null, string preset = "")
    {
        if (_store is not null)
            return;
        _store = new LookSettings(file is null ? null : Xanadu.Core.Storage.GamePaths.Full(file));
        Interface = Index(UiThemePresets.Interface, preset);
        Code = Index(UiThemePresets.Code, preset);
        if (_store.Load() is { } saved)
        {
            Interface = Index(UiThemePresets.Interface, saved.Interface);
            Code = Index(UiThemePresets.Code, saved.Code);
            foreach ((string name, Color colour) in saved.Custom)
                if (UiThemeSlots.TryParse(name, out Slot slot))
                    Custom[slot] = colour;
        }

        // XANADU_LOOK=<interface>|<code> wears presets for this run, over what is saved, for shots.
        if (Environment.GetEnvironmentVariable("XANADU_LOOK") is { Length: > 0 } requested)
        {
            string[] names = requested.Split('|');
            Interface = Index(UiThemePresets.Interface, names[0]);
            Code = Index(UiThemePresets.Code, names.Length > 1 ? names[1] : names[0]);
        }

        Wear();
    }

    public static void PickInterface(int index)
    {
        Interface = Math.Clamp(index, 0, UiThemePresets.Interface.Count - 1);
        Changed();
    }

    public static void PickCode(int index)
    {
        Code = Math.Clamp(index, 0, UiThemePresets.Code.Count - 1);
        Changed();
    }

    /// <summary>Sets <paramref name="slot"/> by hand; <paramref name="keep"/> false shows it without saving, as a picker drag does.</summary>
    public static void Set(Slot slot, Color colour, bool keep = true)
    {
        Custom[slot] = colour;
        if (keep)
            Changed();
        else
            Wear();
    }

    /// <summary>Gives <paramref name="slot"/> back to the presets.</summary>
    public static void Reset(Slot slot)
    {
        if (Custom.Remove(slot))
            Changed();
    }

    /// <summary>Every colour back to the presets.</summary>
    public static void ResetAll()
    {
        Custom.Clear();
        Changed();
    }

    private static void Changed()
    {
        Wear();
        _store?.Save(new LookFile(UiThemePresets.Interface[Interface].Name, UiThemePresets.Code[Code].Name,
            [.. Custom.Select(pair => (pair.Key.ToString(), pair.Value))]));
    }

    private static void Wear()
    {
        UiThemeRoles look = UiThemePresets.Compose(UiThemePresets.Interface[Interface].Look, UiThemePresets.Code[Code].Look);
        foreach ((Slot slot, Color colour) in Custom)
            look = UiThemeSlots.With(look, slot, colour);
        UiThemes.Restyle(UiThemes.Tools, look);
    }

    private static int Index<T>(IReadOnlyList<UiPreset<T>> presets, string name)
    {
        for (int i = 0; i < presets.Count; i++)
            if (presets[i].Name == name)
                return i;
        return 0;
    }
}
