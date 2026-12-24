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

    private const string Engine = "module t.sounds;\npublic sound Tick = \"Assets/Audio/a.flac\";\npublic sound Hit = \"Assets/Audio/b.flac\";\n";
    private const string Game = """
        module t.game;
        using t.sounds;
        sound Boom = "Assets/Audio/c.flac";
        component Heard { uint which; }
        void Listen(ref Heard h) { h.which = Tick + Hit * 10 + Boom * 100; }
        void Frame() { Listen(); }
        """;

    [Test]
    public void ThePlanListsThemInProgramOrder()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("t/sounds.xs", Engine), ("t/game.xs", Game)]);
        Assert.That(plan.Sounds, Is.EqualTo(new[] { "Assets/Audio/a.flac", "Assets/Audio/b.flac", "Assets/Audio/c.flac" }));
    }

    [Test]
    public void AFileOutOfQuotesIsAProblem() =>
        Assert.That(() => SpineBackend.CompileFrames([("t/bad.xs", "module t.bad;\nsound Tick = Assets;\nvoid Frame() { }\n")]),
            Throws.Exception.With.Message.Contains("names its file in quotes"));
}
