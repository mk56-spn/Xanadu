using System.Collections.Generic;
using Xanadu.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// Materials as looks on their rows' entities (Docs/xslang/spine.md §8.6 stage 2): a row whose material's stack has a
/// port draws with the port's look in place of its recording (or over it: text recoloured). The old stack <c>Assets/Shaders/&lt;Group&gt;/&lt;name&gt;</c>
/// is the Spine module <c>&lt;group&gt;.&lt;name&gt;</c>, and its look reads that module's component: the row's entity gets
/// it, each material value going to the field of the same name (or, for a look keyed by a tag, the tag), and the
/// <c>ItemLook</c> tag, which
/// <c>canvas_look_rects</c> places it by. A row that stops being one loses them again.
/// </summary>
/// <param name="sampled">A canvas texture's bindless index, 0 when it has none: what a material texture becomes in the
/// look's field of the same name.</param>
internal sealed class SpineLooks(ISpineWorld world, Func<ulong, uint> sampled)
{
    private const string Tag = "ItemLook";

    /// <summary>What a row's entity was last sent: its material, at which version, as which component.</summary>
    private readonly record struct Sent(CanvasMaterial Material, int Version, string Component);

    private readonly Dictionary<uint, Sent> _sent = [];
    private readonly HashSet<uint> _seen = [];
    private readonly List<uint> _left = [];
    private readonly Dictionary<string, int> _waiting = new(StringComparer.Ordinal);
    private int _loads;

    /// <summary>Rows above the line drawn by the old path because their material has no port yet, by shader, last frame.</summary>
    public IReadOnlyDictionary<string, int> Waiting => _waiting;

    /// <summary>
    /// Whether the Spine draws <paramref name="material"/> as a look: its stack has a port in the loaded plan, and it
    /// hands the stack nothing a look can't take yet (views of subtrees).
    /// </summary>
    public bool Has(CanvasMaterial material) =>
        world.Active && material.Source is null && material.Views.Count == 0 &&
        world.LookOf(Module(material.Shader)) is not null;

    /// <summary>
    /// Whether <paramref name="material"/>'s look paints over its row's recorded primitives (text recoloured), so the row
    /// keeps them, cut into a canvas run of its own; otherwise the look paints a quad in their place.
    /// </summary>
    public bool OverRecording(CanvasMaterial material) => world.LookOf(Module(material.Shader))?.OverRecording == true;

    /// <summary>Starts a frame: no row seen yet, nothing counted.</summary>
    public void Begin()
    {
        _seen.Clear();
        _waiting.Clear();
        // A new plan starts with an empty world: nothing sent to the old one is there.
        if (_loads != world.Loads)
            _sent.Clear();
        _loads = world.Loads;
    }

    /// <summary>A row above the line whose material has no port: it stays on the old path, and is counted.</summary>
    public void Wait(CanvasMaterial material) =>
        _waiting[material.Shader] = _waiting.GetValueOrDefault(material.Shader) + 1;

    /// <summary>A look row this frame: its look's values go up when they are new or changed.</summary>
    public void Show(uint entity, CanvasMaterial material)
    {
        _seen.Add(entity);
        // A texture is readied for sampling only for frames that ask for it, so every frame asks again.
        foreach ((_, Handle texture) in material.Textures)
            sampled(texture.Id);
        if (_sent.TryGetValue(entity, out Sent was) && ReferenceEquals(was.Material, material) && was.Version == material.Version)
            return;
        SpineLook look = world.LookOf(Module(material.Shader))!;
        string component = look.Kind;
        if (was.Component is { } old && old != component)
            world.Remove((int)entity, old);

        if (look.IsTag)
        {
            world.Add((int)entity, component, []);
            world.Add((int)entity, Tag, []);
            _sent[entity] = new Sent(material, material.Version, component);
            return;
        }

        SpineValue value = world.Value(component);
        foreach ((string name, Vector4 v) in material.Values)
            if (value.TryField(name, out _))
                value.SetChannels(name, v);
        foreach ((string name, int n) in material.Integers)
            if (value.TryField(name, out Xanadu.Slang.Spine.SpineFieldSlot field))
            {
                if (field is { Whole: true, Size: 4 })
                    value.Set(name, n);
                else
                    value.SetChannels(name, new Vector4(n, 0, 0, 0));
            }
        foreach ((string name, Handle texture) in material.Textures)
            if (value.TryField(name, out _))
                value.Set(name, sampled(texture.Id));
        world.Add((int)entity, value);
        world.Add((int)entity, Tag, []);
        _sent[entity] = new Sent(material, material.Version, component);
    }

    /// <summary>Ends a frame: every row not shown this frame takes its look off.</summary>
    public void End()
    {
        _left.Clear();
        foreach (uint entity in _sent.Keys)
            if (!_seen.Contains(entity))
                _left.Add(entity);
        foreach (uint entity in _left)
        {
            int e = (int)entity;
            world.Remove(e, _sent[entity].Component);
            world.Remove(e, Tag);
            world.Remove(e, "DrawRect");
            _sent.Remove(entity);
        }
    }

    /// <summary>An old stack's path as its port's module: <c>Assets/Shaders/Game/note_background</c> is <c>game.note_background</c>.</summary>
    public static string Module(string shader)
    {
        string path = shader.Replace('\\', '/');
        const string root = "Assets/Shaders/";
        if (path.StartsWith(root, StringComparison.Ordinal))
            path = path[root.Length..];
        int slash = path.IndexOf('/');
        return slash < 0 ? path : path[..slash].ToLowerInvariant() + "." + path[(slash + 1)..].Replace('/', '.');
    }
}
