using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Ctrl+B reaches names a Spine module declares (Docs/xslang/spine.md §12.6).</summary>
[TestFixture]
public sealed class SpineDeclarationsTests
{
    private const string Module = """
        module game.swarm.swarm;
        use engine.input;
        /// The ship.
        public component Ship { float2 at; }
        public tag SwarmFloor;
        [Default(1.5)] uniform float spawnRate;
        pool Buffer swarmBinds[1] { type: Bind, rows: 32 };
        public const uint SwarmWidth = 1920u;
        float2 swarmField(SpinePixelInput px)
        {
            float2 inner = px.at;
            return inner;
        }
        system swarm_start
            once
        {
        }
        """;

    private static readonly SlangLibraryDeclarations Found = SlangLibraryDeclarations.FromModules([], [("/s/game/swarm/swarm.xs", Module)]);

    [TestCase("Ship", 3)]
    [TestCase("SwarmFloor", 4)]
    [TestCase("spawnRate", 5)]
    [TestCase("swarmBinds", 6)]
    [TestCase("SwarmWidth", 7)]
    [TestCase("swarmField", 8)]
    [TestCase("swarm_start", 13)]
    public void EachTopLevelNameIsFound(string name, int line) =>
        Assert.That(Found.Find($"x = {name};", 5)?.Line, Is.EqualTo(line));

    [Test]
    public void AModuleIsFoundByItsUse() =>
        Assert.That(Found.Find("using game.swarm.swarm;", 18), Is.EqualTo(new LibraryPlace("/s/game/swarm/swarm.xs", 0, 0)));

    [Test]
    public void ALocalIsNot() => Assert.That(Found.Find("x = inner;", 5), Is.Null);

    [Test]
    public void TheOutlineHasTheModulesItemsAndNotItsUses() =>
        Assert.That(SlangOutline.Find(Module).Select(entry => $"{entry.KindLabel} {entry.Name}"), Is.EqualTo(new[]
        {
            "type Ship", "type SwarmFloor", "global spawnRate", "global swarmBinds", "global SwarmWidth", "function swarmField", "system swarm_start",
        }));
}
