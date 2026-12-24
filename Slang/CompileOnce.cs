using System;
using System.Threading;

namespace Xanadu.Slang;

/// <summary>
/// Something compiled once however many ask for it: the first makes it, the others wait and say what it says. One that was
/// stopped, or hasn't moved in <see cref="StuckAfter"/>, is nobody's to wait for (<see cref="Dead"/>): whoever asks next
/// starts it afresh, so a compile that hangs can't take the next one with it.
/// </summary>
public sealed class CompileOnce<T>
{
    private readonly Lazy<T> _made;
    private readonly CompileProgress _progress = CompileProgress.Current ?? new CompileProgress();

    public CompileOnce(Func<T> make) => _made = new Lazy<T>(() => _progress.Run(make));

    /// <summary>Whether it is made.</summary>
    public bool Made => _made.IsValueCreated;

    public bool Dead => !Made && (_progress.Stopped || _progress.Still > CompileLimits.StuckAfter);

    /// <summary>What was made; throws what making it did.</summary>
    public T Get()
    {
        CompileProgress? mine = CompileProgress.Current;
        mine?.WaitFor(_progress);
        try
        {
            return _made.Value;
        }
        finally
        {
            mine?.WaitFor(null);
        }
    }

    /// <summary>
    /// What <paramref name="find"/> has, asked again when the one it had was stopped by someone else: what is shared is
    /// stopped by whoever began it, and this caller still wants it. <paramref name="drop"/> takes out one that failed.
    /// </summary>
    public static T Get(Func<CompileOnce<T>> find, Action<CompileOnce<T>> drop)
    {
        for (;;)
        {
            CompileOnce<T> once = find();
            try
            {
                return once.Get();
            }
            catch (Exception e)
            {
                drop(once);
                if (!Stops(e) || CompileProgress.Current is null or { Stopped: true } || ReferenceEquals(once._progress, CompileProgress.Current))
                    throw;
            }
        }
    }

    private static bool Stops(Exception e) => e is OperationCanceledException || e is AggregateException { InnerException: OperationCanceledException };
}

/// <summary>How long a compile is waited for.</summary>
public static class CompileLimits
{
    /// <summary>One program takes Slang or the driver a few seconds at the worst: with nothing finished in this long, nothing will be.</summary>
    public static TimeSpan StuckAfter { get; set; } = TimeSpan.FromSeconds(60);
}
