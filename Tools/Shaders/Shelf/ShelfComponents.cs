using System.Collections.Generic;
using Friflo.Engine.ECS;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Handle = Xanadu.Core.Maths.Handle;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// A stack the tool knows, one entity each, made when the tool starts or the stack is made, deleted with it. Its
/// <see cref="Xanadu.Core.Name"/> is its path (<c>Assets/Shaders/Lab/particles</c>), so a path finds it
/// (<see cref="Shelf.Stack"/>); the open one is <see cref="Xanadu.Core.Selected"/>.
/// </summary>
internal struct ShelvedStack : ITag;

/// <summary>The one entity holding what the disk last said: every folder and stack under the root.</summary>
internal struct ShaderPlaces(IReadOnlyList<ShaderPlace> places) : IComponent
{
    public IReadOnlyList<ShaderPlace> Value = places;
}

/// <summary>A stack's files as edited, while they differ from its folder's. Moves keep them; saving or reverting drops them.</summary>
internal struct UnsavedFiles(List<StackFile> files) : IComponent
{
    public List<StackFile> Value = files;
}

/// <summary>A stack's files as its folder holds them, as last read or saved.</summary>
internal struct SavedFiles(List<StackFile> files) : IComponent
{
    public List<StackFile> Value = files;
}

/// <summary>A card in the grid; its <see cref="Xanadu.Core.Subject"/> is its stack.</summary>
internal struct StackCard : ITag;

/// <summary>
/// A stack too heavy to draw live in the grid (the Lab's): the frame-sized texture its card shows, and the offscreen
/// item drawing it for <see cref="Left"/> more frames (none once it settles).
/// </summary>
internal struct Still : IComponent
{
    public Texture Target;
    public Handle Root;
    public int Left;
}
