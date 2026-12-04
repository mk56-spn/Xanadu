using Friflo.Engine.ECS;
using Xanadu.Model.Animation;

namespace Xanadu.Model.Ecs.Components;

/// <summary>
/// The player's bone puppet as posed this frame: the rig and its pose (root at
/// the feet, facing right, rig units = playfield units); the rig stack places
/// the bones on the GPU. Written by the puppet system from the body's state; the drawer
/// draws its Xif parts on those bones in place of the plain body.
/// </summary>
public struct Puppet() : IComponent
{
    public RigPackage? Package;

    /// <summary>The pose itself: which art each part shows, its layer and opacity.</summary>
    public RigPose? Pose;

    /// <summary>The clip it is in (or fading to), for checking.</summary>
    public string Clip = "";
}
