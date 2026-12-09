using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Logic.Editor;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Editor.Intents;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Screens.Editor;

/// <summary>Shows the ECS metadata panel and syncs its text fields to editor state.</summary>
public sealed class EditorMetadataSystem(EntityStore entities) : QuerySystem<LevelInfo, Playhead>
{
    private readonly EntityStore _entities = entities;

    /// <summary>The metadata text fields, hidden ones too: each edits the property its tag names.</summary>
    private readonly ArchetypeQuery<TextField> _fields = entities.Query<TextField>()
        .AnyTags(Tags.Get<LevelNameField, ArtistField, DifficultyField>()).WithDisabled();

    /// <summary>LEVEL INFO (<see cref="ToggleLevelInfo"/>): shows the panel at its home, or hides it.</summary>
    public static void Toggle(Entity panel)
    {
        if (panel.IsNull || !panel.HasComponent<Position>())
            return;

        panel.GetComponent<Position>().Value = panel.GetComponent<EditorPanel>().Home;
        panel.AddTag<Moved>();
        UiLayout.SetHidden(panel, !UiLayout.IsHidden(panel));
    }

    protected override void OnUpdate()
    {
        Entity editor = EditorSceneQuery.First<LevelInfo, Playhead>(_entities);

        Entity panel = EditorPanel.Find(_entities, EditorPanelKind.Metadata);
        if (editor.IsNull || panel.IsNull)
            return;

        _fields.EachEntity(new SyncField(_entities, editor, editor.GetComponent<LevelInfo>()));
    }

    /// <summary>
    /// An unfocused field shows the level's value; a focused one sends what is typed to the editor when it differs.
    /// </summary>
    private readonly struct SyncField(EntityStore store, Entity editor, LevelInfo level) : IEachEntity<TextField>
    {
        public void Execute(ref TextField field, int id)
        {
            Tags tags = store.GetEntityById(id).Tags;
            string current = tags.Has<LevelNameField>() ? level.Name : tags.Has<ArtistField>() ? level.Artist : level.Difficulty;
            if (!tags.Has<TextFieldFocused>())
            {
                if (field.Value != current)
                    field.Value = current;
                return;
            }

            if (field.Value == current)
                return;
            if (tags.Has<LevelNameField>())
                editor.EmitSignal(new SetLevelName(field.Value));
            else if (tags.Has<ArtistField>())
                editor.EmitSignal(new SetLevelArtist(field.Value));
            else
                editor.EmitSignal(new SetLevelDifficulty(field.Value));
        }
    }
}
