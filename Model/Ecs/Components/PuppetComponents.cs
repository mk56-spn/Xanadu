using Friflo.Engine.ECS;
using Xanadu.Model.Animation;

namespace Xanadu.Model.Ecs.Components;

/// <summary>
/// The player's bone puppet as posed this frame: the rig and how it plays (root at
/// the feet, facing right, drawn <see cref="Scale"/> times its size); the rig stack places
/// the bones on the GPU. Written by the puppet system from the body's state; the drawer
/// draws its Xif parts on those bones in place of the plain body.
/// </summary>
public struct Puppet() : IComponent
{
    public RigPackage? Package;

    /// <summary>What it is drawn as: which art each part shows, its layer and opacity, and the steps the GPU poses it by.</summary>
    public RigPlay? Play;

    /// <summary>The clip it is in (or fading to), for checking.</summary>
    public string Clip = "";

    /// <summary>Playfield units per rig unit: what fits the rig to the body box.</summary>
    public float Scale = 1f;
}
