using NUnit.Framework;

[assembly: Parallelizable(ParallelScope.All)]

namespace Xanadu.Slang.Tests;

/// <summary>
/// Before any test compiles: the suites compile every shipped stack several ways, side by side, so they take more Slang
/// sessions than the host's four (<see cref="SlangNative.MostSessions"/>; about 200 MB each, kept until the run ends).
/// </summary>
[SetUpFixture]
public sealed class TestSessions
{
    [OneTimeSetUp]
    public void TakeMoreSessions()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XANADU_SLANG_SESSIONS")))
            Environment.SetEnvironmentVariable("XANADU_SLANG_SESSIONS", Math.Clamp(Environment.ProcessorCount * 3 / 4, 8, 12).ToString());
    }
}
