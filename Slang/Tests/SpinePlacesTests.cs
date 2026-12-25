using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang;

namespace Xanadu.Slang.Tests;

/// <summary>The slots a game's buffers take beside the engine's.</summary>
[TestFixture]
public sealed class SpinePlacesTests
{
    private const int Room = SpinePlaces.Slots - SpinePlan.FirstUserSlot;

    [Test]
    public void AGamesSlotsPassOverTheEnginesHoweverFarBackThoseAre()
    {
        HashSet<int> engine = [20, 21, 239, 240, 241, 299];
        int[] game = SpinePlaces.Left(engine, Room - engine.Count);
        Assert.That(game, Is.Unique.And.Length.EqualTo(Room - engine.Count));
        Assert.That(game.Any(engine.Contains), Is.False);
        Assert.That(game, Is.All.InRange(SpinePlan.FirstUserSlot, SpinePlaces.Slots - 1));
    }

    [Test]
    public void AGameWithMoreBuffersThanSlotsLeftIsRefused() =>
        Assert.Throws<XsError>(() => SpinePlaces.Left(new HashSet<int> { 20, 299 }, Room - 1));
}
