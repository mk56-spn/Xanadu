using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Late-read warnings in frame lists (Docs/xslang/frame-lists.md §1.2): reading data written only later warns unless [LastFrame].</summary>
[TestFixture]
public sealed class FrameLateReadTests
{
    private static IReadOnlyList<XsError> Warnings(string source) =>
        FrameProgram.Of([("late.xs", source)]).Warnings;

    [Test]
    public void ReadingASingletonWrittenOnlyLaterWarns()
    {
        const string src = """
            singleton Score { uint value; uint shown; }
            void Frame() { Show(); Add(); }
            void Show() { Score.shown = Score.value; }
            void Add() { Score.value++; }
            """;

        IReadOnlyList<XsError> warnings = Warnings(src);
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0].Problem, Does.Contain("Score.value"));
        Assert.That(warnings[0].Problem, Does.Contain("Frame/Show"));
        Assert.That(warnings[0].Problem, Does.Contain("Frame/Add"));
        Assert.That(warnings[0].Problem, Does.Contain("[LastFrame]"));
    }

    [Test]
    public void LastFrameSuppressesTheWarning()
    {
        const string src = """
            singleton Score { uint value; uint shown; }
            void Frame() { Show(); Add(); }
            [LastFrame] void Show() { Score.shown = Score.value; }
            void Add() { Score.value++; }
            """;

        Assert.That(Warnings(src), Is.Empty);
    }

    [Test]
    public void WritingBeforeReadingDoesNotWarn()
    {
        const string src = """
            singleton Score { uint value; uint shown; }
            void Frame() { Add(); Show(); }
            void Add() { Score.value++; }
            void Show() { Score.shown = Score.value; }
            """;

        Assert.That(Warnings(src), Is.Empty);
    }

    [Test]
    public void ReadingAComponentWrittenOnlyLaterWarns()
    {
        const string src = """
            component Pos { float x; }
            component Drawn { float x; }
            void Frame() { Copy(); Move(); }
            void Copy(in Pos p, ref Drawn d) { d.x = p.x; }
            void Move(ref Pos p) { p.x += 1; }
            """;

        IReadOnlyList<XsError> warnings = Warnings(src);
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0].Problem, Does.Contain("Pos"));
    }

    [Test]
    public void ReadingInsideAHelperCountsForItsCaller()
    {
        const string src = """
            singleton Score { uint value; uint shown; }
            void Frame() { Show(); Add(); }
            uint readScore() { return Score.value; }
            void Show() { Score.shown = readScore(); }
            void Add() { Score.value++; }
            """;

        Assert.That(Warnings(src), Has.Count.EqualTo(1));
    }

    [Test]
    public void UpdatingAFieldDoesNotWarnAboutItself()
    {
        const string src = """
            singleton Clock { float t; }
            void Frame() { Tick(); }
            void Tick() { Clock.t = Clock.t + 1; }
            """;

        Assert.That(Warnings(src), Is.Empty);
    }
}
