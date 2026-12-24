using System.Collections.Generic;
using Friflo.Engine.ECS;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Where the session's preview draws this frame (its slot, or the stage while expanded), and where the shader last saw the pointer on it.</summary>
internal struct PreviewPlace(Rect2 box) : IComponent
{
    public Rect2 Box = box;

    /// <summary>Only over the preview; elsewhere the shader keeps where it last was (the middle at first).</summary>
    public Vector2 Pointer = box.GetCenter();
}

/// <summary>The UI section shows: the preview's widgets are being laid out by hand, so the game gets neither pointer nor keys.</summary>
internal struct Designing : ITag;

/// <summary>The texts as the clips last read them (they follow the typing, not the last compile), and where each text is in the whole.</summary>
internal struct ClipsRead() : IComponent
{
    public int Version = -1;
    public List<Placed> Places = [];
}

/// <summary>How many lines of the key guide fit under the values; -1 before it was fitted.</summary>
internal struct GuideLines() : IComponent
{
    public int Value = -1;
}
