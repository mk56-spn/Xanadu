using System.Collections.Generic;
using System.Threading;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Rendering;

/// <summary>
/// Builds canvas effects behind the scenes: the Slang compile and the driver's pipelines, on worker threads, in the
/// order asked, with whatever a frame is waiting on moved to the front. The frame never builds one itself: it takes
/// what is done (<see cref="TryTake"/>) and draws plain until then, while the bar along the bottom says what is going on.
/// </summary>
internal sealed class ShaderQueue : IBackgroundWork, IDisposable
{
    private sealed class Job(string key, string label, Func<CanvasEffect?> build)
    {
        public string Key { get; } = key;
        public string Label { get; } = label;
        public Func<CanvasEffect?> Build { get; } = build;
        public bool Finished;
        public bool Dropped;
        public CanvasEffect? Result;
        public readonly ManualResetEventSlim Done = new();
    }

    private readonly object _lock = new();
    private readonly LinkedList<Job> _pending = [];
    private readonly Dictionary<string, Job> _jobs = [];
    private readonly List<string> _running = [];
    private readonly Thread[] _workers;
    private int _done, _total;
    private string? _waitingKey;
    private bool _stopping;

    /// <param name="workers">Threads building at once: each holds a Slang session and a driver compile, so a few, not one a core.</param>
    public ShaderQueue(int workers)
    {
        _workers = new Thread[workers];
        for (int i = 0; i < workers; i++)
        {
            _workers[i] = new Thread(Work) { IsBackground = true, Name = $"shader builder {i + 1}", Priority = ThreadPriority.BelowNormal };
            _workers[i].Start();
        }
    }

    public (int Done, int Total) Progress
    {
        get
        {
            lock (_lock)
                return (_done, _total);
        }
    }

    public string Current
    {
        get
        {
            lock (_lock)
                return string.Join(", ", _running);
        }
    }

    public string? Waiting
    {
        get
        {
            lock (_lock)
                return _waitingKey is { } key && _jobs.TryGetValue(key, out Job? job) && !job.Finished ? job.Label : null;
        }
    }

    /// <summary>Asks for an effect to be built; nothing happens if it already is asked for.</summary>
    public void Enqueue(string key, string label, Func<CanvasEffect?> build, bool front = false)
    {
        lock (_lock)
        {
            if (_jobs.ContainsKey(key))
            {
                if (front)
                    Expedite(key);
                return;
            }
            if (_done >= _total)
                _done = _total = 0;
            var job = new Job(key, label, build);
            _jobs[key] = job;
            _total++;
            if (front)
                _pending.AddFirst(job);
            else
                _pending.AddLast(job);
            Monitor.Pulse(_lock);
        }
    }

    public bool Requested(string key)
    {
        lock (_lock)
            return _jobs.ContainsKey(key);
    }

    /// <summary>The built effect (null when it didn't build) once it is done, taken off the queue; false while it is not.</summary>
    /// <param name="wanted">A frame is waiting on it: move it to the front and say so on the bar.</param>
    public bool TryTake(string key, out CanvasEffect? effect, bool wanted = true)
    {
        lock (_lock)
        {
            effect = null;
            if (!_jobs.TryGetValue(key, out Job? job))
                return false;
            if (!job.Finished)
            {
                if (wanted)
                {
                    Expedite(key);
                    _waitingKey = key;
                }
                return false;
            }
            _jobs.Remove(key);
            if (_waitingKey == key)
                _waitingKey = null;
            effect = job.Result;
            return true;
        }
    }

    /// <summary>Blocks until the effect is built (shot runs, which must draw the real thing): front of the queue first.</summary>
    public CanvasEffect? Wait(string key)
    {
        Job? job;
        lock (_lock)
        {
            if (!_jobs.TryGetValue(key, out job))
                return null;
            Expedite(key);
        }
        job.Done.Wait();
        TryTake(key, out CanvasEffect? effect, wanted: false);
        return effect;
    }

    /// <summary>Drops a request: not built if it hasn't started, thrown away (and freed) if it has.</summary>
    public void Forget(string key)
    {
        lock (_lock)
        {
            if (!_jobs.Remove(key, out Job? job))
                return;
            if (_pending.Remove(job))
                _done++;
            else if (job.Finished)
                job.Result?.Dispose();
            else
                job.Dropped = true;
        }
    }

    private void Expedite(string key)
    {
        if (!_jobs.TryGetValue(key, out Job? job) || job.Finished)
            return;
        LinkedListNode<Job>? node = _pending.Find(job);
        if (node is null || node == _pending.First)
            return;
        _pending.Remove(node);
        _pending.AddFirst(node);
    }

    private void Work()
    {
        while (true)
        {
            Job job;
            lock (_lock)
            {
                while (_pending.Count == 0 && !_stopping)
                    Monitor.Wait(_lock);
                if (_stopping)
                    return;
                job = _pending.First!.Value;
                _pending.RemoveFirst();
                _running.Add(job.Label);
            }

            CanvasEffect? result = null;
            try
            {
                result = job.Build();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Shader {job.Label} failed to build; drawing plain.\n{exception.Message}");
            }

            lock (_lock)
            {
                _running.Remove(job.Label);
                _done++;
                job.Result = result;
                job.Finished = true;
                if (job.Dropped)
                    result?.Dispose();
            }
            job.Done.Set();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _stopping = true;
            Monitor.PulseAll(_lock);
        }
        foreach (Thread worker in _workers)
            worker.Join(TimeSpan.FromSeconds(30));
        foreach (Job job in _jobs.Values)
            if (job.Finished)
                job.Result?.Dispose();
    }
}
