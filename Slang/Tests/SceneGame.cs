using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Host;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>A world with the host's own scene session, played a frame at a time until its probe says something.</summary>
internal sealed class SceneGame
{
    private readonly SpinePlan _plan;
    private readonly FrameProbe _probe;
    private readonly SceneHostSession _session;

    public SceneGame(SpinePlan plan, FrameProbe probe, SceneHostSession session)
    {
        (_plan, _probe, _session) = (plan, probe, session);
        _session.Use(plan);
    }

    public uint[] Run()
    {
        _session.Frame(_plan, _probe.World);
        return _probe.Run();
    }

    public uint[] Act(uint what, Func<uint[], bool> until, int still = 4)
    {
        _probe.World.Bridge.SetScalar("act", in what);
        return Until(p => p[0] == what && until(p), still);
    }

    /// <summary>Plays until <paramref name="until"/>, and <paramref name="still"/> frames more so a wrong second answer would show.</summary>
    public uint[] Until(Func<uint[], bool> until, int still = 4)
    {
        uint[] seen = Run();
        var time = System.Diagnostics.Stopwatch.StartNew();
        while (!until(seen))
        {
            Assert.That(time.Elapsed.TotalSeconds, Is.LessThan(8), $"never came; the world says {string.Join(" ", seen.Take(13))}; the host {string.Join(" / ", _session.TakeNotices().Select(n => n.Message))}");
            seen = Run();
        }
        for (int i = 0; i < still; i++)
            seen = Run();
        Assert.That(until(seen), "it stays so");
        return seen;
    }
}

/// <summary>A store in memory.</summary>
internal sealed class SceneMemory : ISceneStore
{
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> All = new();
    public bool Exists(string name) => All.ContainsKey(name);
    public byte[]? Read(string name) => All.GetValueOrDefault(name);
    public DateTime? Written(string name) => All.ContainsKey(name) ? DateTime.UtcNow : null;
    public string? Write(string name, byte[] bytes) { All[name] = bytes; return null; }
    public string? Delete(string name) { All.TryRemove(name, out _); return null; }
}
