using System.Collections.Generic;
using Friflo.Engine.ECS;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Handle = Xanadu.Core.Maths.Handle;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// A stack the tool knows, one entity each, made when the tool starts or the stack is made, deleted with it. Its
/// <see cref="Xanadu.Core.Name"/> is its path (<c>Assets/Shaders/Learn/planet</c>), so a path finds it
/// (<see cref="Shelf.Stack"/>); the open one is <see cref="Xanadu.Core.Selected"/>.
/// </summary>
internal struct ShelvedStack : ITag;

/// <summary>The one entity holding what the disk last said: every folder and stack under the root.</summary>
internal struct ShaderPlaces(IReadOnlyList<ShaderPlace> places) : IComponent
{
    public IReadOnlyList<ShaderPlace> Value = places;
}


/// <summary>A card in the grid; its <see cref="Xanadu.Core.Subject"/> is its stack.</summary>
internal struct StackCard : ITag;
