using System.Collections.Generic;
using Xanadu.Core.Items;
using Xanadu.Core.Keys;
using Xanadu.Model.Animation;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>A bone channel the turn keys alongside the parts: a value per turn angle and clip time.</summary>
internal readonly record struct TurnBoneTrack(string Bone, RigChannelProperty Property, Func<float, float, float> Value);

/// <summary>
/// Builds the starter character's 2.5D parts and bakes how they turn into
/// ordinary clip keys. Parts come in clusters drawn as one: every member's ink
/// first, then every fill, so the lines run round the cluster's outside only.
/// At each sampled angle the clusters are sorted by depth into draw layers;
/// shells slide and foreshorten round the axis and swap views, all as keys on
/// <see cref="RigChannelProperty.TranslationX"/>, <see cref="RigChannelProperty.ScaleX"/>,
/// <see cref="RigChannelProperty.Visible"/>, <see cref="RigChannelProperty.Art"/>
/// and <see cref="RigChannelProperty.Layer"/>. Nothing new at runtime: the rig
/// plays like any other.
/// </summary>
internal sealed class StarterTurntable(RigPackage package)
{
    private const string InkSuffix = "_ink";

    private readonly List<StarterTurnPart[]> _clusters = [];

    /// <summary>Each node's rest values by id, field name to value: what a clip need not key.</summary>
    private readonly Dictionary<string, Dictionary<string, float>> _rest = [];

    /// <summary>A cluster of parts drawn as one, in this order; its nearest member's depth sorts it.</summary>
    public void Cluster(params StarterTurnPart[] members) => _clusters.Add(members);

    /// <summary>Adds every cluster's ink and fill nodes to the package, posed at turn angle <paramref name="theta"/>.</summary>
    public void Build(float theta)
    {
        int[] layers = Layers(theta);
        for (int c = 0; c < _clusters.Count; c++)
        {
            foreach (StarterTurnPart part in _clusters[c])
            {
                if (part.Ink > 0f && part.Art.Count > 0)
                    AddInk(part, theta, layers[c]);
            }
            foreach (StarterTurnPart part in _clusters[c])
                AddFill(part, null, theta, layers[c]);
        }
    }

    /// <summary>
    /// A clip turning the character: <paramref name="angle"/> gives the turn at
    /// each clip time, sampled <paramref name="samples"/> times across it, with
    /// <paramref name="bones"/> keyed at the same times.
    /// </summary>
    public RigClip Bake(string id, float duration, int samples, bool loop, Func<float, float> angle, IReadOnlyList<TurnBoneTrack> bones)
    {
        var clip = new RigClip { Id = id, Duration = duration, Loop = loop, LoopEnd = duration };
        for (int k = 0; k <= samples; k++)
        {
            float time = duration * k / samples;
            float theta = angle(time);
            int[] layers = Layers(theta);
            for (int c = 0; c < _clusters.Count; c++)
            {
                foreach (StarterTurnPart part in _clusters[c])
                    KeyPart(clip, part, theta, layers[c], time, part.Ink > 0f && part.Art.Count > 0);
                if (k == 0)
                    KeyUnmirrored(clip, _clusters[c]);
            }
            foreach (TurnBoneTrack track in bones)
                Key(clip, RigChannelTarget.Bone, track.Bone, track.Property, time, track.Value(theta, time), held: false);
        }
        Prune(clip);
        return clip;
    }

    /// <summary>Each cluster's draw layer at the angle: its rank by depth, back to front, centred on 0.</summary>
    private int[] Layers(float theta)
    {
        int count = _clusters.Count;
        var order = new int[count];
        var depth = new float[count];
        for (int c = 0; c < count; c++)
        {
            order[c] = c;
            depth[c] = float.MinValue;
            foreach (StarterTurnPart part in _clusters[c])
                depth[c] = MathF.Max(depth[c], part.At(theta).Depth);
        }
        Array.Sort(order, (a, b) => depth[a] != depth[b] ? depth[a].CompareTo(depth[b]) : a.CompareTo(b));
        var layers = new int[count];
        for (int rank = 0; rank < count; rank++)
            layers[order[rank]] = rank - count / 2;
        return layers;
    }

    private void AddInk(StarterTurnPart part, float theta, int layer)
    {
        TurnState state = part.At(theta);
        var ink = new RigAttachment { BoneId = part.Bone, ZOrder = layer, Hidden = !state.Visible, Transform = Place(part, state) };
        ink.Id = part.Id + InkSuffix;
        Remember(ink.Id, state, layer);
        ink.Geometry.Polygons.Add(StarterPath.Ink(part.Art[0], part.Ink, StarterPalette.InkColour));
        if (part.Views.Count > 0)
        {
            List<XifGeometry> alternates = ink.NeedAlternates();
            foreach (List<XifPolygon> view in part.Views)
                alternates.Add(new XifGeometry { Polygons = [StarterPath.Ink(view[0], part.Ink, StarterPalette.InkColour)] });
        }
        package.Add(ink);
    }

    private void AddFill(StarterTurnPart part, Xif? parent, float theta, int layer, bool shown = true)
    {
        TurnState state = part.At(theta);
        state = state with { Visible = state.Visible && shown };
        var fill = new RigAttachment
        {
            BoneId = parent is null ? part.Bone : "",
            ZOrder = layer,
            Hidden = !state.Visible,
            Transform = Place(part, state),
        };
        fill.Id = part.Id;
        Remember(fill.Id, state, layer);
        fill.Geometry.Polygons.AddRange(part.Art);
        if (part.Views.Count > 0)
        {
            List<XifGeometry> alternates = fill.NeedAlternates();
            foreach (List<XifPolygon> view in part.Views)
                alternates.Add(new XifGeometry { Polygons = [.. view] });
        }
        if (part.Masked)
            fill.Node.Modules.Add(new XifClipMask { Enabled = true });
        package.Add(fill, parent);
        foreach (StarterTurnPart child in part.Children)
            AddFill(child, fill.Node, theta, layer, state.Visible);
    }

    private void Remember(string id, TurnState state, int layer) =>
        _rest[id] = new Dictionary<string, float>
        {
            ["x"] = state.X, ["scale_x"] = state.ScaleX, ["visible"] = state.Visible ? 1f : 0f, ["art"] = 0f, ["layer"] = layer,
        };

    private static Transform2D Place(StarterTurnPart part, TurnState state) =>
        new(0f, new Vector2(state.ScaleX, 1f), 0f, new Vector2(state.X, part.Pivot.Y));

    private static void KeyPart(RigClip clip, StarterTurnPart part, float theta, int layer, float time, bool inked, bool shown = true)
    {
        TurnState state = part.At(theta);
        // A part shows only while the part it rides does.
        state = state with { Visible = state.Visible && shown };
        KeyState(clip, part.Id, state, layer, time);
        if (inked)
            KeyState(clip, part.Id + InkSuffix, state, layer, time);
        foreach (StarterTurnPart child in part.Children)
            KeyPart(clip, child, theta, layer, time, inked: false, state.Visible);
    }

    /// <summary>
    /// A part mirrored at rest is stored as half a turn with its height flipped
    /// (a transform's x scale never goes negative), so a clip that keys its x
    /// scale also keys those two back, or the mirror would stay on top of it.
    /// </summary>
    private static void KeyUnmirrored(RigClip clip, StarterTurnPart[] cluster)
    {
        foreach (StarterTurnPart part in cluster)
        {
            if (!part.Mirror)
                continue;
            foreach (string id in (ReadOnlySpan<string>)[part.Id, part.Id + InkSuffix])
            {
                Key(clip, RigChannelTarget.Attachment, id, RigChannelProperty.Rotation, 0f, 0f, held: true);
                Key(clip, RigChannelTarget.Attachment, id, RigChannelProperty.ScaleY, 0f, 1f, held: true);
            }
        }
    }

    private static void KeyState(RigClip clip, string id, TurnState state, int layer, float time)
    {
        Key(clip, RigChannelTarget.Attachment, id, RigChannelProperty.TranslationX, time, state.X, held: false);
        Key(clip, RigChannelTarget.Attachment, id, RigChannelProperty.ScaleX, time, state.ScaleX, held: false);
        Key(clip, RigChannelTarget.Attachment, id, RigChannelProperty.Visible, time, state.Visible ? 1f : 0f, held: true);
        Key(clip, RigChannelTarget.Attachment, id, RigChannelProperty.Art, time, state.Art, held: true);
        Key(clip, RigChannelTarget.Attachment, id, RigChannelProperty.Layer, time, layer, held: true);
    }

    private static void Key(RigClip clip, RigChannelTarget target, string id, RigChannelProperty property, float time, float value, bool held)
    {
        KeyChannel channel = clip.Need(RigChannels.New(target, id, property).Address);
        // A held value only needs a key where it changes.
        if (held && channel.Keys.Count > 0 && channel.Keys[^1].Value == value)
            return;
        channel.Keys.Add(new Keyframe { Time = time, Value = value });
    }

    /// <summary>Drops a part's channels whose every key holds the value its rest pose already has.</summary>
    private void Prune(RigClip clip) =>
        clip.Channels.RemoveAll(channel =>
        {
            if (!_rest.TryGetValue(channel.Address.Node, out Dictionary<string, float>? rest) ||
                !rest.TryGetValue(channel.Address.Field, out float value))
                return false;
            return channel.Keys.TrueForAll(key => MathF.Abs(key.Value - value) < 1e-4f);
        });
}
