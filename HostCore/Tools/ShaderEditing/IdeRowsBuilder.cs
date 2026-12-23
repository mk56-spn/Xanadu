using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What a row of INSPECT or RESOURCES does (<c>ide.requests</c>' <c>IdeAct*</c>, a <c>uint4</c> sent beside the row): a pass or
/// resource of the plan (<see cref="A"/> its number + 1, <see cref="B"/> <see cref="Watchable"/> | <see cref="Watched"/>),
/// an entity (<see cref="A"/> its id + 1), a singleton's field (<see cref="A"/> its number), a component's field (<see cref="A"/> its number, <see cref="B"/> how many
/// numbers, <see cref="C"/> the field's scalar | <see cref="Editable"/>), or a component or tag worn (<see cref="A"/> its
/// kind's number + 1).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct IdeRowAct(uint Do, uint A, uint B, uint C)
{
    public const uint None = 0, Plan = 1, Entity = 2, Field = 3, Kind = 4, Value = 5;
    public const uint Watchable = 1, Watched = 2;
    public const uint Float = 0, Int = 1, UInt = 2, Editable = 256;
}

/// <summary>
/// Rows of a GPU tree (<c>ui.ui2d_tree</c>) made in pre-order: each names its parent's place, is keyed by its path (so the
/// tree keeps its folds and selection across lists), and carries what it does (<see cref="IdeRowAct"/>) and its numbers.
/// A row with rows under it is a branch, opened when it arrives if the builder <c>reveals</c> (a list of a new shape).
/// </summary>
internal sealed class IdeRowsBuilder(bool reveal, int most = 256)
{
    private readonly List<IdeFileRow> _rows = [];
    private readonly List<IdeRowAct> _acts = [];
    private readonly List<Vector4> _nums = [];
    private readonly List<string> _paths = [];

    public int Count => _rows.Count;

    /// <summary>Adds a row under <paramref name="parent"/> (-1: at the top), keyed by its <paramref name="id"/> there; -1 once full.</summary>
    public int Add(string name, int parent, string id, IdeRowAct act = default, Vector4 numbers = default, uint flags = 0, uint colour = 0)
    {
        if (_rows.Count >= most || (parent >= 0 && parent >= _rows.Count))
            return -1;
        string path = parent < 0 ? id : _paths[parent] + "/" + id;
        if (parent >= 0)
        {
            IdeFileRow above = _rows[parent];
            above.Flags |= IdeFileRow.Branch | (reveal ? IdeFileRow.Reveal : 0);
            _rows[parent] = above;
        }
        _rows.Add(new IdeFileRow
        {
            Name = IdeFileRow.Name48.Of(Plain(name)),
            Parent = parent < 0 ? IdeFileRow.None : (uint)parent,
            Key = KeyOf(path),
            Flags = flags | (act.Do is IdeRowAct.Plan or IdeRowAct.Entity or IdeRowAct.Kind ? IdeFileRow.Pickable : 0),
            Colour = colour,
        });
        _acts.Add(act);
        _nums.Add(numbers);
        _paths.Add(path);
        return _rows.Count - 1;
    }

    public IdeFileRow[] Rows => [.. _rows];
    public IdeRowAct[] Acts => [.. _acts];
    public Vector4[] Numbers => [.. _nums];

    /// <summary><paramref name="text"/> in the characters the GPU's font holds: the host's dots, times and ellipses spelt plainly.</summary>
    public static string Plain(string text) => text.Replace(" · ", ", ").Replace("·", ",").Replace("×", "x").Replace("…", "...");

    /// <summary>A theme colour as a row's label colour (RGBA8, red in the low byte).</summary>
    public static uint Colour(UiPaint.Slot slot) =>
        Packed(UiPaint.Resolve(UiPaint.Role(slot), UiThemes.All[UiThemes.IndexOf(UiThemes.Tools)]));

    /// <summary>A colour as RGBA8, red in the low byte; never 0, which a row reads as the theme's.</summary>
    public static uint Packed(Color c) =>
        (uint)(Math.Clamp(c.R, 0f, 1f) * 255f + 0.5f) | (uint)(Math.Clamp(c.G, 0f, 1f) * 255f + 0.5f) << 8
            | (uint)(Math.Clamp(c.B, 0f, 1f) * 255f + 0.5f) << 16 | Math.Max((uint)(Math.Clamp(c.A, 0f, 1f) * 255f + 0.5f), 1u) << 24;

    /// <summary>Whether two lists of rows are the same, byte for byte.</summary>
    public static bool Same<T>(T[] a, T[] b) where T : struct =>
        MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));

    /// <summary>A row's key: its path hashed (FNV-1a), never 0.</summary>
    public static uint KeyOf(string path)
    {
        uint hash = 2166136261;
        foreach (char c in path)
            hash = (hash ^ c) * 16777619;
        return hash == 0 ? 1 : hash;
    }
}
