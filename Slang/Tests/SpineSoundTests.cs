using System;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>A program's <c>sound</c>s are numbered across it and listed in the plan for the host to play.</summary>
[TestFixture]
public sealed class SpineSoundTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Engine = "module t.sounds;\nsound Tick = \"Assets/Audio/a.flac\";\nsound Hit = \"Assets/Audio/b.flac\";\n";
    private const string Game = """
        module t.game;
        use t.sounds;
        sound Boom = "Assets/Audio/c.flac";
        component Heard { uint which; }
        system listen
            each entity e (inout Heard h)
        {
            h.which = Tick + Hit * 10u + Boom * 100u;
        }
        """;

    [Test]
    public void ThePlanListsThemInProgramOrder()
    {
        SpinePlan plan = SpineBackend.Compile([("t/sounds.xs", Engine), ("t/game.xs", Game)]);
        Assert.That(plan.Sounds, Is.EqualTo(new[] { "Assets/Audio/a.flac", "Assets/Audio/b.flac", "Assets/Audio/c.flac" }));
    }

    [Test]
    public void AFileOutOfQuotesIsAProblem() =>
        Assert.That(() => SpineBackend.Compile([("t/bad.xs", "module t.bad;\nsound Tick = Assets;\n")]),
            Throws.Exception.With.Message.Contains("names its file in quotes"));
}
