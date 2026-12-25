using NUnit.Framework;

[assembly: Parallelizable(ParallelScope.All)]

namespace Xanadu.Slang.Tests;

/// <summary>
/// Before any test compiles: cap Slang sessions at 2–4 (<see cref="SlangNative.MostSessions"/>; ~200 MB each)
/// so parallel suites stay fast without eating gigabytes of native RAM.
/// </summary>
[SetUpFixture]
public sealed class TestSessions
{
    [OneTimeSetUp]
    public void TakeMoreSessions()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XANADU_SLANG_SESSIONS")))
            Environment.SetEnvironmentVariable("XANADU_SLANG_SESSIONS", Math.Clamp(Environment.ProcessorCount / 4, 2, 4).ToString());
    }
}
