using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class SlangSessionPoolTests
{
    [Test]
    public void DedicatedWorkerThreadsCapConcurrencyAndEvictIdleSessions()
    {
        int nextHandle = 0, created = 0, destroyed = 0, trims = 0, active = 0, peakActive = 0;
        var workerThreads = new ConcurrentDictionary<int, byte>();
        var pool = new SlangSessionPool(
            maxWorkers: 2,
            create: () =>
            {
                Interlocked.Increment(ref created);
                return new IntPtr(Interlocked.Increment(ref nextHandle));
            },
            destroy: _ => Interlocked.Increment(ref destroyed),
            trimSoon: () => { },
            trimNow: () => Interlocked.Increment(ref trims),
            extraIdleMs: 60,
            lastIdleMs: 180);

        using var bothEntered = new CountdownEvent(2);
        using var release = new ManualResetEventSlim(false);
        Task<int>[] tasks = [.. Enumerable.Range(0, 6).Select(i => Task.Run(() => pool.Run(session =>
        {
            Assert.That(session, Is.Not.EqualTo(IntPtr.Zero));
            Assert.That(Thread.CurrentThread.Name, Is.EqualTo("slang worker"));
            workerThreads.TryAdd(Environment.CurrentManagedThreadId, 0);
            int now = Interlocked.Increment(ref active);
            int prev;
            while (now > (prev = Volatile.Read(ref peakActive)))
                Interlocked.CompareExchange(ref peakActive, now, prev);
            try
            {
                if (bothEntered.CurrentCount > 0)
                    bothEntered.Signal();
                release.Wait(500);
                return i;
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        })))];

        Assert.That(bothEntered.Wait(2000), Is.True, "two workers ran side by side");
        release.Set();
        Assert.That(Task.WhenAll(tasks).GetAwaiter().GetResult(), Is.EqualTo((int[])[0, 1, 2, 3, 4, 5]));
        Assert.That(peakActive, Is.EqualTo(2));
        Assert.That(created, Is.EqualTo(2));
        Assert.That(workerThreads.Count, Is.EqualTo(2), "work stayed on dedicated worker threads");

        Assert.That(() => Volatile.Read(ref destroyed), Is.EqualTo(2).After(2000, 20), "both idle sessions destroyed");
        Assert.That(Volatile.Read(ref trims), Is.GreaterThanOrEqualTo(2), "trim ran when idle sessions exited");
    }

    [Test]
    public void ExceptionsPropagateWithoutLosingTheSession()
    {
        int created = 0, destroyed = 0;
        var pool = new SlangSessionPool(
            maxWorkers: 1,
            create: () => new IntPtr(Interlocked.Increment(ref created)),
            destroy: _ => Interlocked.Increment(ref destroyed),
            trimSoon: () => { },
            trimNow: () => { },
            extraIdleMs: 60,
            lastIdleMs: 120);

        Assert.Throws<InvalidOperationException>(() => pool.Run<int>(_ => throw new InvalidOperationException("boom")));
        Assert.That(pool.Run(s => (int)s), Is.EqualTo(1), "same session survived a compile exception");
        Assert.That(() => Volatile.Read(ref destroyed), Is.EqualTo(1).After(1500, 20));
    }
}
