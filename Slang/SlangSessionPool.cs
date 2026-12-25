using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace Xanadu.Slang;

/// <summary>
/// Pool of dedicated worker threads, each owning one native Slang session: keeps Slang's
/// allocations out of the .NET thread pool's glibc arenas and destroys idle sessions
/// (extra parallel workers after <see cref="ExtraIdleMs"/>, the last warm worker after
/// <see cref="LastIdleMs"/>) so their native RAM returns to the OS.
/// </summary>
internal sealed class SlangSessionPool(int maxWorkers, Func<IntPtr> create, Action<IntPtr> destroy, Action trimSoon, Action trimNow, int extraIdleMs = 5_000, int lastIdleMs = 30_000)
{
    private readonly SemaphoreSlim _free = new(maxWorkers, maxWorkers);
    private readonly Lock _gate = new();
    private readonly List<Worker> _idle = [];

    public T Run<T>(Func<IntPtr, T> work)
    {
        _free.Wait();
        T result = default!;
        Exception? error = null;
        using var done = new ManualResetEventSlim(false);
        try
        {
            lock (_gate)
            {
                Worker worker;
                if (_idle.Count > 0)
                {
                    worker = _idle[^1];
                    _idle.RemoveAt(_idle.Count - 1);
                }
                else
                {
                    worker = new Worker(this);
                }
                worker.Assign(session => result = work(session), done, ex => error = ex);
            }
            done.Wait();
        }
        finally
        {
            _free.Release();
        }
        if (error is not null)
            ExceptionDispatchInfo.Throw(error);
        return result;
    }

    private sealed class Worker
    {
        private readonly SlangSessionPool _pool;
        private readonly AutoResetEvent _wake = new(false);
        private Action<IntPtr>? _job;
        private ManualResetEventSlim? _done;
        private Action<Exception>? _onError;
        private bool _busy;

        public Worker(SlangSessionPool pool)
        {
            _pool = pool;
            new Thread(Loop) { IsBackground = true, Name = "slang worker" }.Start();
        }

        /// <summary>Called under <see cref="_gate"/>.</summary>
        public void Assign(Action<IntPtr> job, ManualResetEventSlim done, Action<Exception> onError)
        {
            _busy = true;
            _job = job;
            _done = done;
            _onError = onError;
            _wake.Set();
        }

        private void Loop()
        {
            IntPtr session = IntPtr.Zero;
            try
            {
                for (;;)
                {
                    Action<IntPtr>? job;
                    Action<Exception>? onError;
                    lock (_pool._gate)
                    {
                        job = _job;
                        onError = _onError;
                        _job = null;
                        _onError = null;
                    }
                    if (job is not null)
                    {
                        bool sessionOk = true;
                        try
                        {
                            if (session == IntPtr.Zero)
                                session = _pool.CreateSession();
                            job(session);
                        }
                        catch (Exception ex)
                        {
                            sessionOk = session != IntPtr.Zero;
                            onError?.Invoke(ex);
                        }

                        ManualResetEventSlim done;
                        lock (_pool._gate)
                        {
                            done = _done!;
                            _done = null;
                            _busy = false;
                            if (sessionOk)
                                _pool._idle.Add(this);
                        }
                        done.Set();
                        _pool.TrimSoon();
                        if (!sessionOk)
                            break;
                        continue;
                    }

                    int timeout;
                    lock (_pool._gate)
                        timeout = _pool._idle.Count > 1 ? _pool.ExtraIdleMs : _pool.LastIdleMs;

                    if (!_wake.WaitOne(timeout))
                    {
                        lock (_pool._gate)
                        {
                            if (_busy || _job is not null)
                                continue;
                            _pool._idle.Remove(this);
                        }
                        break;
                    }
                }
            }
            finally
            {
                if (session != IntPtr.Zero)
                {
                    _pool.DestroySession(session);
                    _pool.TrimNow();
                }
                _wake.Dispose();
            }
        }
    }

    private int ExtraIdleMs => extraIdleMs;
    private int LastIdleMs => lastIdleMs;
    private IntPtr CreateSession() => create();
    private void DestroySession(IntPtr session) => destroy(session);
    private void TrimSoon() => trimSoon();
    private void TrimNow() => trimNow();
}
