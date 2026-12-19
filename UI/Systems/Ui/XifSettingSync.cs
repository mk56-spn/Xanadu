using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Items;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// The XIF editor's settings that aren't value fields (<see cref="XifEditorSystem"/> runs those): a pick among
/// <c>[Options]</c> names, and a <c>[Colour]</c> with its picker. Each edit is one undo step; a picker drag is one gesture.
/// </summary>
internal static class XifSettingSync
{
    public static void Sync(ref XifEditor editor, Xif item, XifSettingField setting)
    {
        if (setting.Field.IsNull)
            return;
        if (setting.Colour && setting.Field.HasComponent<UiColorField>())
            Colour(ref editor, item, setting);
        else if (setting.Options is not null && setting.Field.HasComponent<Dropdown>())
            Choice(ref editor, item, setting);
    }

    /// <summary>
    /// A colour: the picker dragged shows on the item as it goes and lands as one gesture; one typed, dropped or picked
    /// is one edit; otherwise the field shows the item's value (after an undo too).
    /// </summary>
    private static void Colour(ref XifEditor editor, Xif item, XifSettingField setting)
    {
        Entity field = setting.Field;
        string name = setting.Name;
        int channels = setting.Shown.Length;
        if (UiColorField.TakeLive(field, out Color live))
        {
            if (!setting.Dragging)
            {
                XifEditorRequest.BeginGesture(editor);
                setting.Dragging = true;
            }
            XifEditing.SetParam(item, name, UiValueFields.FromColour(live, channels));
            XifEditorRequest.Changed(editor);
        }

        if (UiColorField.TakeCommit(field, out Color picked))
        {
            float[] values = UiValueFields.FromColour(picked, channels);
            if (setting.Dragging)
            {
                XifEditing.SetParam(item, name, values);
                XifEditorRequest.EndGesture(editor);
                setting.Dragging = false;
            }
            else
                XifEditorRequest.Edit(editor, () => XifEditing.SetParam(item, name, values));
            editor.Status = $"{UiValueFields.SettingLabel(name)} SET";
        }

        if (!UiColorField.IsEditing(field))
            UiColorField.Show(field, UiValueFields.AsColour(
                item.Get<XifShader>()?.Params.TryGetValue(name, out float[]? stored) == true ? stored! : setting.Shown));
    }

    /// <summary>
    /// A setting with named choices: a pick in its list sets the value (one
    /// undo step); a value changed elsewhere (undo) moves the list to it.
    /// </summary>
    private static void Choice(ref XifEditor editor, Xif item, XifSettingField setting)
    {
        ref Dropdown dropdown = ref setting.Field.GetComponent<Dropdown>();
        IReadOnlyList<string> options = setting.Options!;
        string name = setting.Name;
        if (dropdown.Selected != (int)setting.Shown[0])
        {
            float[] values = [dropdown.Selected];
            XifEditorRequest.Edit(editor, () => XifEditing.SetParam(item, name, values));
            editor.Status = $"{UiValueFields.SettingLabel(name)}: {options[dropdown.Selected].ToUpperInvariant()}";
        }
        else if (item.Get<XifShader>()?.Params.TryGetValue(name, out float[]? stored) == true && stored.Length > 0)
        {
            dropdown.Selected = Math.Clamp((int)MathF.Round(stored[0]), 0, options.Count - 1);
        }

        setting.Shown[0] = dropdown.Selected;
    }
}
