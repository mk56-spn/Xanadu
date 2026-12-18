using System.Collections.Generic;
using Friflo.Engine.ECS;
using MoonWorks.Graphics;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;
using Handle = Xanadu.Core.Maths.Handle;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// A stack the tool knows, one entity each, made when the tool starts or the stack is made, deleted with it. Its
/// <see cref="Xanadu.Core.Name"/> is its path (<c>Assets/Shaders/Learn/planet</c>), so a path finds it
/// (<see cref="Shelf.Stack"/>); the open one is <see cref="Xanadu.Core.Selected"/>.
/// </summary>
internal struct ShelvedStack : ITag;

/// <summary>A stack made in the tool and not opened yet: the first time it opens it becomes the game (<see cref="IdeGame.Claim"/>).</summary>
internal struct JustMade : ITag;

/// <summary>
/// The one entity holding what the disk last said: every folder and stack under the root, and the Spine's packages with
/// the projects they make (<see cref="ShaderProjects"/>).
/// </summary>
internal struct ShaderPlaces(IReadOnlyList<ShaderPlace> places, IReadOnlyList<ShaderPackage> packages) : IComponent
{
    public IReadOnlyList<ShaderPlace> Value = places;
    public IReadOnlyList<ShaderPackage> Packages = packages;
    public IReadOnlyList<ShaderProject> Projects = ShaderProjects.Of(packages);
}


/// <summary>A card in the grid; its <see cref="Xanadu.Core.Subject"/> is its stack.</summary>
internal struct StackCard : ITag;
