using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>A stack's fixture: its name, and the lists it sizes (list name, size expression).</summary>
public sealed record StackFixture(string Name, IReadOnlyList<(string List, string Size)> Sizes);

/// <summary>
/// Fixtures: a hosted stack's inputs written in the stack (<c>fixture name { … }</c>, <see cref="XsFixtures"/>), so the
/// IDE runs it with no host. The IDE lists them (<see cref="Of"/>) and asks for one (<see cref="Request"/>); unasked, the
/// game never compiles them.
/// </summary>
public static class FixtureNodes
{
    /// <summary>The uniform the IDE appends to pick a fixture: this, then its name.</summary>
    public const string Prefix = "xanaduFixture_";

    /// <summary><paramref name="source"/> asking for the fixture <paramref name="name"/> (the IDE's compile).</summary>
    public static string Request(string source, string name) => source + $"\nuniform float4 {Prefix}{name};\n";

    /// <summary>The fixtures <paramref name="source"/> declares, in order.</summary>
    public static List<StackFixture> Of(string source) => XsFixtures.Of(source);
}
