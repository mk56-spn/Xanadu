using System.Collections.Generic;
using System.IO;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Items;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;
using Xanadu.Model.Levels;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Logic.Animator.Commands;

/// <summary>
/// Owns the shared XIF editor in the animator: it edits the node of the
/// selected part, chain or cloth (its polygons and shader), records edits on the animator's
/// undo history, and offers the common shaders, since a rig belongs to no map
/// with shader slots. This is how parts are drawn. A part is edited where it
/// is, on its bone in the preview: the editor goes see-through and its field
/// lines sit on the part, and the preview still zooms and pans under it. Chain and
/// cloth art and skinned parts have no one place, so they edit in the shape box.
/// Either way the preview draws the item through the real drawer and its
/// shader; the editor only draws the lines and points over it.
/// </summary>
public sealed class AnimatorXif(EntityStore store)
{
    private static readonly IReadOnlyList<XifShaderChoice> Choices = BuildChoices();
    private static readonly IReadOnlyList<XifShaderChoice> LayerChoices = BuildLayerChoices();

    /// <summary>Builds the editor (see <see cref="XifEditorPanel.Build"/>) and has a new owner answer it for the animator in <paramref name="store"/>.</summary>
    public static Entity Build(UiNode layer, Rect2 area, Vector2 screen, UiNode lines, EntityStore store)
    {
        Entity panel = XifEditorPanel.Build(layer, area, screen, Choices, LayerChoices, lines, XifShaderPresets.All);
        var owner = new AnimatorXif(store);
        panel.AddSignalHandler<XifEditorFrameDue>(signal =>
        {
            ref XifEditorFrame frame = ref signal.Entity.GetComponent<XifEditorFrame>();
            (Xif Item, string Title)? target = owner.Target;
            frame.Item = target?.Item;
            frame.Title = target?.Title ?? "";
            Transform2D? onBone = target is null ? null : owner.OnBone;
            frame.Placement = onBone;
            frame.Opacity = onBone is null ? 1f : OnBoneOpacity;
            frame.DrawsItem = true; // the preview draws every item itself, on its bone or in the shape box
        });
        panel.AddSignalHandler<EditAsked>(signal => owner.Edit(signal.Event.Change));
        panel.AddSignalHandler<EditGestureStarted>(_ => AnimatorHistoryCommands.BeginGesture(owner.Session));
        panel.AddSignalHandler<EditGestureEnded>(_ => owner.EndGesture());
        panel.AddSignalHandler<EditChanged>(_ => owner.Changed());
        return panel;
    }

    private Entity Session => AnimatorSession.Find(store);

    /// <summary>
    /// What is being drawn: the selected chain's or cloth's node, or the selected part's
    /// node, or, while the part shows an alternate at the playhead, that
    /// alternate (a stand-in node sharing the alternate's geometry, so edits
    /// land in it). A part that only streams particles has no shape; the
    /// particle editor shows for it instead.
    /// </summary>
    private (Xif Item, string Title)? Target
    {
        get
        {
            Entity session = Session;
            if (session.IsNull || AnimatorPreviewMode.IsOn(session))
                return null;

            AnimatorDocument document = session.GetComponent<AnimatorDocument>();
            RigPackage package = document.Package;
            int chain = session.GetComponent<AnimatorSelection>().Chain;
            if (chain >= 0 && chain < package.Chains.Count)
                return (package.Chains[chain].Node, $"{package.Chains[chain].Id}  chain art");
            int cloth = AnimatorSelected.Cloth(session);
            if (cloth >= 0 && cloth < package.Cloths.Count)
                return (package.Cloths[cloth].Node, $"{package.Cloths[cloth].Id}  cloth art");

            int index = AnimatorSelected.Part(session);
            if (index < 0)
                return null;
            RigAttachment part = package.Attachments[index];
            if (part.Particles is not null && part.Node.Polygons.Count == 0)
                return null;

            RigAttachmentState[] states = document.Runtime.Pose.AttachmentStates;
            int art = index < states.Length ? states[index].Art : 0;
            if (art < 1 || art >= part.ArtCount)
                return (part.Node, $"{part.Id}  art");

            XifGeometry geometry = part.Art(art);
            // An alternate draws with its part's shader, so the stand-in shares that module too.
            XifShader? shader = part.Node.Get<XifShader>();
            if (_alternate is null || !ReferenceEquals(_alternate.Get<XifGeometry>(), geometry) ||
                (shader is not null && !ReferenceEquals(_alternate.Get<XifShader>(), shader)))
            {
                _alternate = new Xif { Name = $"{part.Id} art {art}", Modules = { geometry } };
                if (shader is not null)
                    _alternate.Modules.Add(shader);
            }
            return (_alternate, $"{part.Id}  art {art}");
        }
    }

    private Xif? _alternate;

    /// <summary>
    /// How solid the editor's extra dimming and shape box draw while a part is
    /// edited on its bone: not at all. The editor's own see-through backing
    /// already sits between the character and the part.
    /// </summary>
    public const float OnBoneOpacity = 0f;

    /// <summary>
    /// The selected part's place on screen, as the preview draws it: its bone's
    /// pose at the playhead under the preview's zoom and pan. Null for chain
    /// art, a skinned part (its mesh bends) or anything else with no one place.
    /// </summary>
    private Transform2D? OnBone
    {
        get
        {
            Entity session = Session;
            if (session.GetComponent<AnimatorSelection>().Chain >= 0 || AnimatorSelected.Cloth(session) >= 0)
                return null;
            int index = AnimatorSelected.Part(session);
            AnimatorDocument document = session.GetComponent<AnimatorDocument>();
            RigPackage package = document.Package;
            if (index < 0 || index >= package.Attachments.Count || package.Attachments[index].Mesh is not null)
                return null;

            RigPose pose = AnimatorGeometry.PreviewPose(document, AnimatorModes.Of(session));
            Transform2D[] bones = RigRig.WorldBones(package, pose);
            Transform2D[] parts = RigRig.WorldAttachments(package, pose, bones);
            Rect2 area = AnimatorGeometry.PanelArea(session.GetComponent<AnimatorUi>().Preview);
            return AnimatorGeometry.PreviewPlacement(area, session.GetComponent<AnimatorPreviewView>()) * parts[index];
        }
    }

    private void Edit(Action change)
    {
        Entity session = Session;
        AnimatorHistoryCommands.Edit(session, change);
        Changed();
    }

    private void EndGesture()
    {
        AnimatorHistoryCommands.EndGesture(Session);
        Changed();
    }

    /// <summary>Redraws the rig's art in the preview.</summary>
    private void Changed()
    {
        Entity session = Session;
        if (!session.IsNull)
            session.GetComponent<AnimatorDocument>().EffectsVersion++;
    }

    private static List<XifShaderChoice> BuildLayerChoices()
    {
        var choices = new List<XifShaderChoice>();
        foreach (string path in CommonShaders.Layers)
            choices.Add(new XifShaderChoice(Path.GetFileNameWithoutExtension(path).ToUpperInvariant(), XifShaderRef.OfCommon(path)));
        return choices;
    }

    /// <summary>
    /// "None", then every stack on disk, tabbed by its folder: the game's own first,
    /// the rest by name, loose ones last. Read once, when the animator first builds.
    /// </summary>
    private static List<XifShaderChoice> BuildChoices()
    {
        const string first = "Game";
        var choices = new List<XifShaderChoice> { new("NONE", new XifShaderRef(), TabName(first)) };
        IEnumerable<string> stacks = CommonShaders.All()
            .Where(CommonShaders.IsKnown)
            .OrderBy(path => CommonShaders.CategoryOf(path) switch
            {
                first => 0,
                CommonShaders.Loose => 2,
                _ => 1,
            })
            .ThenBy(CommonShaders.CategoryOf, StringComparer.Ordinal)
            .ThenBy(path => path, StringComparer.Ordinal);
        foreach (string path in stacks)
        {
            choices.Add(new XifShaderChoice(CommonShaders.NameOf(path).ToUpperInvariant(), XifShaderRef.OfCommon(path),
                TabName(CommonShaders.CategoryOf(path))));
        }
        return choices;
    }

    private static string TabName(string category) => category.ToUpperInvariant();
}
