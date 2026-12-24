using System;
using System.Collections.Generic;
using System.Linq;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>Why a scene operation failed, as <c>engine.scene</c>'s <c>Problem</c> numbers it.</summary>
internal enum SceneProblem : uint { None, Missing, Broken, Disk, TooBig, WorldFull, ParentGone, Unknown }

/// <summary>What came of an ask, as <c>engine.scene</c>'s <c>SceneAnswer</c>.</summary>
internal readonly record struct SceneAnswer(uint Op, uint File, uint Scene, uint Entities, uint Version, uint Problem);

/// <summary>What one slot holds: 0 nothing, 1 a saved game, 2 a file that can't be read; its version and age.</summary>
internal readonly record struct SceneSlot(uint State, uint Version, uint MinutesOld, uint Unused);

/// <summary>
/// Tells a world with <c>engine.scene</c> what came of its asks, how far the running one is and what its slots hold, in the library's
/// inboxes. A world without the library has none of them and is told nothing.
/// </summary>
internal sealed class SceneAnswers
{
    private const int Rows = 32;
    private static readonly InboxId<SceneAnswer> AnswersIn = new("sceneAnswers");
    private static readonly InboxId<uint> ProgressIn = new("sceneProgress");
    private static readonly InboxId<SceneSlot> SlotsIn = new("sceneSlots");

    private readonly Queue<SceneAnswer> _waiting = new();
    private (uint Asks, uint Done, uint All) _said;
    private bool _heard;

    /// <summary>Whether the plan has the library.</summary>
    public bool Heard => _heard;
    public bool Waiting => _waiting.Count > 0;

    public void Use(SpinePlan plan)
    {
        _waiting.Clear();
        _said = default;
        _heard = plan.Inboxes.Any(i => i.Name == AnswersIn.Name);
    }

    public void Add(SceneHostOp op, SceneProblem problem, uint entities = 0u, uint version = 0u)
    {
        if (_heard)
            _waiting.Enqueue(new SceneAnswer(op.Code, op.FileIndex, op.SceneId, entities, version, (uint)problem));
    }

    /// <summary>Sends what waits, a frame's worth of it, and the progress when it changed.</summary>
    public void Send(IGpuBridge bridge, uint asks, uint done, uint all)
    {
        if (!_heard)
            return;
        if (_waiting.Count > 0)
        {
            int n = Math.Min(Rows, _waiting.Count);
            Span<SceneAnswer> rows = bridge.WriteInbox(AnswersIn, n);
            for (int i = 0; i < n; i++)
                rows[i] = _waiting.Dequeue();
        }
        if (_said == (asks, done, all))
            return;
        _said = (asks, done, all);
        Span<uint> words = bridge.WriteInbox(ProgressIn, 3);
        (words[0], words[1], words[2]) = _said;
    }

    public void SendSlots(IGpuBridge bridge, SceneSlot[] slots) => slots.CopyTo(bridge.WriteInbox(SlotsIn, slots.Length));

    /// <summary>The problem an error of the scene step is to a game.</summary>
    public static SceneProblem ProblemOf(SpineScene.Response response) => (SpineScene.Error)response.A switch
    {
        SpineScene.Error.Format or SpineScene.Error.Empty => SceneProblem.Broken,
        SpineScene.Error.EntityLimit => SceneProblem.WorldFull,
        SpineScene.Error.ParentDead => SceneProblem.ParentGone,
        SpineScene.Error.TooBig => SceneProblem.TooBig,
        _ => SceneProblem.Unknown,
    };
}
