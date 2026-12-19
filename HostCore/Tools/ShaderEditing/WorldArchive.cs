using System;
using System.Collections.Generic;
using Xanadu.Core.Storage;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// SAVE WORLD and LOAD WORLD for a running Spine world (Docs/engine.md step 6): a snapshot spilled to RAM is exported
/// as a portable backup (plan identity, layout, clock, tape, kept surfaces and every buffer's bytes) through Storage's
/// world backup store; loading installs it in RAM and puts it back by carry, by name when the plan changed. Asks the
/// run for a snapshot through its normal path, so a paused world reruns its held frame to take it.
/// </summary>
internal sealed class WorldArchive(WorldRun run, IRunStage stage)
{
    public const int SaveSlot = -2, LoadSlot = -3;

    private readonly Queue<(string Text, bool Good)> _notices = new();
    private string? _saving;
    private bool _requested;
    private SpineBackupTape? _tape;

    /// <summary>The newest world-file message for the bar, or null.</summary>
    public (string Text, bool Good)? TakeNotice() => _notices.Count > 0 ? _notices.Dequeue() : null;

    /// <summary>Puts a restore's note on the bar: kept surfaces whose name, format, declaration or size changed start clear.</summary>
    public void NoteRestore(ISpineWorld world)
    {
        if (world.RestoreNote is { Length: > 0 } note)
            Report($"restored: {note}", true);
    }

    /// <summary>Writes the world as it stands to the chosen <paramref name="path"/> (asynchronously through a spilled snapshot).</summary>
    public void Save(string path)
    {
        if (!stage.Active || stage.Fault is not null || stage.World is not { } world)
        {
            Report("world not saved: no world is running", false);
            return;
        }
        if (_saving is not null)
        {
            Report($"world not saved: a save of {_saving} is already under way", false);
            return;
        }
        if (WorldBackups.Store is null)
        {
            Report("world not saved: no world backup store is installed", false);
            return;
        }
        (_saving, _requested, _tape) = (path, false, null);
    }

    /// <summary>Each host frame: takes the save's snapshot once the world is settled, then finishes it once it has reached RAM.</summary>
    public void Tick()
    {
        if (_saving is null || stage.World is not { } world)
            return;
        if (!_requested)
        {
            if (!world.Settled)
                return;
            _tape = run.Tape.ToBackup(run.FromStart);
            world.Forget(SaveSlot);
            world.Snapshot(SaveSlot, spill: true, now: true);
            _requested = true;
            run.Again();
            return;
        }
        if (world.SnapshotInfo(SaveSlot) is not { InRam: true })
            return;
        string path = _saving;
        SpineBackupTape tape = _tape ?? run.Tape.ToBackup(run.FromStart);
        (_saving, _requested, _tape) = (null, false, null);
        if (!world.ExportSnapshot(SaveSlot, out SpineBackup? backup) || backup is null)
        {
            world.Forget(SaveSlot);
            Report("world not saved: the snapshot could not be exported", false);
            return;
        }
        world.Forget(SaveSlot);
        backup = backup with { Tape = tape };
        if (WorldBackups.Store is not { } store)
        {
            Report("world not saved: no world backup store is installed", false);
            return;
        }
        (string? saved, string? problem) = store.Save(path, backup);
        Report(saved is not null ? $"world of {tape.Frames.Count} tape frames saved: {saved}" : $"world not saved: {problem}", saved is not null);
    }

    /// <summary>Reads the world saved at <paramref name="path"/> and puts it back, paused; carries by name when the plan changed.</summary>
    public void Load(string path)
    {
        if (WorldBackups.Store is not { } store)
        {
            Report("world not loaded: no world backup store is installed", false);
            return;
        }
        SpineBackup? backup = store.Load(path, out string? problem);
        if (backup is null)
        {
            Report($"world not loaded: {problem}", false);
            return;
        }
        if (!stage.Active || stage.Fault is not null || stage.World is not { } world)
        {
            Report("world not loaded: no world is running", false);
            return;
        }
        try
        {
            if (!run.RestoreWorld(backup, world))
            {
                Report("world not loaded: the world refused it", false);
                return;
            }
            string note = world.RestoreNote is { Length: > 0 } clear ? $"; {clear}" : "";
            Report($"world loaded: {path} (plan {(backup.PlanId.Length > 12 ? backup.PlanId[..12] : backup.PlanId)}, clock {backup.Clock.Time:0.00} s, tape {backup.Tape.Frames.Count}){note}", true);
        }
        catch (SpineWorldFullException full)
        {
            Report($"world not loaded: {full.Message}", false);
        }
    }

    /// <summary>The run started over before the save finished: its snapshot no longer describes this run.</summary>
    public void Cancel()
    {
        if (_saving is null)
            return;
        stage.World?.Forget(SaveSlot);
        (_saving, _requested, _tape) = (null, false, null);
    }

    private void Report(string text, bool good) => _notices.Enqueue((text, good));
}
