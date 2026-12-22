using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tests.Shaders;

/// <summary>Which editor frames a preview may run in, by what its own frames take on the GPU (<see cref="PreviewPace"/>).</summary>
[TestFixture]
public sealed class PreviewPaceTests
{
    private const float Host = 1f / 240;

    [Test]
    public void ALightPreviewRunsInEveryFrame()
    {
        using var pace = new PreviewPace();
        Took(pace, FrameTarget.BudgetMs, 5);
        pace.Yield();
        Assert.That((Runs(pace, 240), pace.Held), Is.EqualTo((240, false)));
    }

    [Test]
    public void OneSlowFrameHoldsNothingBack()
    {
        using var pace = new PreviewPace();
        Took(pace, 1, 5);
        Took(pace, 50, 1);
        Assert.That(pace.Held, Is.False);
        Took(pace, 50, 2);
        Assert.That(pace.Held, Is.True, "three of them are what it costs");
    }

    [TestCase(10, 0.6)]
    [TestCase(40, 0.25)]
    [TestCase(400, 0.08)]
    public void TheHeavierAFrameTheSmallerItsShareOfTheTime(double ms, double most)
    {
        using var pace = new PreviewPace();
        Took(pace, ms, 5);
        Assert.That(ms / pace.PeriodMs, Is.LessThan(most));
        Assert.That(Runs(pace, 240 * 20) * ms / 20_000, Is.LessThan(most).And.GreaterThan(0));
    }

    [Test]
    public void TypingComesBeforeAHeavyPreview()
    {
        using var pace = new PreviewPace();
        Took(pace, 40, 5);
        int ran = 0;
        for (int i = 0; i < 240; i++)
        {
            pace.Yield();
            ran += Runs(pace, 1);
        }
        Assert.That(ran, Is.Zero);
        Assert.That(Runs(pace, 120), Is.GreaterThan(0), "it goes on once the typing stops");
    }

    [Test]
    public void ItIsLetGoOnceItsFramesAreLightAgain()
    {
        using var pace = new PreviewPace();
        Took(pace, 40, 5);
        pace.Restart();
        Assert.That(pace.Held, Is.True, "until the new code is measured");
        Took(pace, 1, 1);
        Assert.That(pace.Held, Is.False);
    }

    private static void Took(PreviewPace pace, double ms, int times)
    {
        for (int i = 0; i < times; i++)
            pace.Took(ms);
    }

    private static int Runs(PreviewPace pace, int frames)
    {
        int ran = 0;
        for (int i = 0; i < frames; i++)
            if (pace.May(Host))
            {
                pace.Ran();
                ran++;
            }
        return ran;
    }
}
