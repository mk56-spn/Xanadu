using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The one GPU world (Docs/gpu-ecs-plan.md, xanadu.world), an archetype store: what XSlang's world (<see cref="XsWorld"/>)
/// needs of it. A stack's components and tags are kinds of the world, a number each (<see cref="Id"/>); the world is the
/// same few <c>[Shared]</c> lists whatever the kinds, and its groups are the library's (<c>[Group]</c> in xanadu.world).
/// </summary>
public static partial class BuildWorld
{
    /// <summary>The label the generated lines carry in Slang's errors.</summary>
    public const string Label = "world (generated)";

    /// <summary>The places the world holds.</summary>
    public const int Size = 65536;

    /// <summary>The group a system that names none runs in.</summary>
    private const string DefaultGroup = "Sim";

    [GeneratedRegex(@"\[\s*Group\s*(?:\([^)]*\)\s*)?\]\s*(?:public\s+)?struct\s+(?<name>\w+)")]
    private static partial Regex Group();

    /// <summary>
    /// The number of <paramref name="kind"/> (a component or tag) of stack <paramref name="owner"/>: a hash of both, so two
    /// stacks' <c>Particle</c>s are two kinds and every stack names one kind the same, never 0.
    /// </summary>
    public static uint Id(string kind, string owner = "")
    {
        uint hash = 2166136261u;
        foreach (char c in Owner(owner) + kind)
            hash = (hash ^ c) * 16777619u;
        return hash == 0 ? 1u : hash;
    }

    /// <summary>
    /// Plain Slang every stack with a world carries: how library code reaches its world, and each component's and tag's
    /// number, so <c>world.get&lt;T&gt;(e)</c> and friends find its column.
    /// </summary>
    internal static string Kinds(IEnumerable<string> components, IEnumerable<string> tags, string owner)
    {
        var made = new StringBuilder("EcsWorld worldReached() { return world.itself(); }\nexport struct WorldReach : IWorldReach { static EcsWorld get() { return worldReached(); } }\n");
        foreach (string component in components)
            made.Append($"extension {component} : IComponent {{ static uint id() {{ return {Id(component, owner)}u; }} }}\n");
        foreach (string tag in tags)
            made.Append($"extension {tag} : ITag {{ static uint id() {{ return {Id(tag, owner)}u; }} }}\n");
        return made.ToString();
    }

    /// <summary>A stack's name as it starts its columns' names: <c>Lab/fountain</c> is <c>Lab_fountain_</c>.</summary>
    private static string Owner(string owner) =>
        owner.Length == 0 || owner.EndsWith('_') ? owner : Regex.Replace(owner, @"\W+", "_").Trim('_') + "_";

    /// <summary>The library's groups, in order (xanadu.world's <c>[Group]</c> structs).</summary>
    internal static List<string> LibraryGroups()
    {
        if (StackLibrary.Named("world") is not { } world)
            return [DefaultGroup];
        return [.. Group().Matches(world.Code).Select(m => m.Groups["name"].Value)];
    }
}
