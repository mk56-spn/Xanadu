using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// When the source of scenes edited live is written, and what for: a SAVE, a game that has to start again from it, or only a
/// pause, for the journal of unsaved edits. It is written off the frame; what is edited meanwhile is for the next time.
/// </summary>
internal sealed class DesignSource(DesignFiles files, DesignWorld game)
{
    /// <summary>How long nothing is edited before the source is written out for the journal of unsaved edits.</summary>
    private const long IdleMs = 1000;

    /// <summary>What waits to be written for, and what the writing on its way is for: SAVE, and the game started again.</summary>
    private bool _save, _rebuild, _saves, _rebuilds;

    /// <summary>What was edited since the source was last written out, and when.</summary>
    private bool _undrafted;
    private long _editedAt, _ran;

    /// <summary>The game starts again once the code is compiled.</summary>
    public bool Starts { get; set; }

    /// <summary>Whether the game goes on as it is: nothing will have it start again.</summary>
    public bool Steady => !Starts && !_rebuild && !_rebuilds;

    /// <summary>What there is to say of a writing done; null when that was said.</summary>
    private string? Says { get; set; }

    public string? TakeSays()
    {
        string? says = Says;
        Says = null;
        return says;
    }

    public void Save() => _save = true;
    public void Rebuild() => _rebuild = true;
    public void Edited() => (_editedAt, _undrafted) = (Environment.TickCount64, true);

    /// <summary>The document is let go of, and what was to be done with it.</summary>
    public void Drop() => (_save, _rebuild, _saves, _rebuilds, _undrafted) = (false, false, false, false, false);

    /// <summary>The document started again from the texts: a SAVE asked for still stands.</summary>
    public void Restarted() => (_rebuild, _saves, _rebuilds, _ran) = (false, false, false, 0);

    /// <summary>
    /// Has the source written while something wants it: a SAVE, the game to start again, or a pause, for the journal of
    /// unsaved edits. What is edited meanwhile is for the next time.
    /// </summary>
    public void Write(Entity session, ShaderCodeEditor code)
    {
        SceneDocument document = files.Document!;
        _rebuild |= game.Lost && !Starts && !_rebuilds;
        if (files.TakeWritten() is { } written)
        {
            (bool save, bool rebuild) = (_saves, _rebuilds);
            (_saves, _rebuilds) = (false, false);
            if (written.FirstOrDefault(w => w.Problem is not null) is { } failed)
            {
                // Nothing is lost: the document has it, and the texts and files are as they were.
                Says = "Not written: " + failed.Problem;
                session.AddComponent(new CompileStatus($"{failed.Step.File}: the widgets edited couldn't be written into the code: {failed.Problem}", UiRole.Bad));
                game.Found();
            }
            else if (save || rebuild)
                Land(session, written, save, rebuild);
            else
                Draft(session, code, written);
        }
        if (files.Writing)
            return;
        bool unwritten = document.Unwritten.Any();
        if ((_save || _rebuild) && !unwritten)
        {
            (bool save, bool rebuild) = (_save, _rebuild);
            (_save, _rebuild) = (false, false);
            Land(session, [], save, rebuild);
        }
        else if (_save || _rebuild || unwritten && _undrafted && Environment.TickCount64 - _editedAt > IdleMs)
        {
            (_saves, _rebuilds, _save, _rebuild, _undrafted) = (_save, _rebuild, false, false, false);
            files.Write();
        }
    }

    /// <summary>The source is there: into the texts, then onto the disk for a SAVE, and into the game when that is to start again.</summary>
    private void Land(Entity session, IReadOnlyList<SceneLowered> written, bool save, bool rebuild)
    {
        if (written.Count > 0 && !Starts && !rebuild)
            session.AddTag<HoldsProgram>();
        files.Take(written);
        StackFiles.Drop(session, FilesState.Drafted);
        bool waits = files.Document!.Unwritten.Any();
        (_undrafted, _editedAt) = (waits, Environment.TickCount64);
        session.SetTag<EditsWaiting>(waits);
        if (save)
        {
            session.EmitSignal(new WriteStack());
            Says = "Saved";
        }
        if (!rebuild)
            return;
        // What was edited while it was written has to be in it too.
        _rebuild = waits;
        if (waits)
            return;
        session.RemoveTag<HoldsProgram>();
        game.Start(files.Spawned(), runsOn: false);
        Starts = true;
    }

    /// <summary>The files as they would be saved, for <see cref="ChangesSystem"/>.</summary>
    private void Draft(Entity session, ShaderCodeEditor code, IReadOnlyList<SceneLowered> written)
    {
        Dictionary<string, string> texts = written.ToDictionary(w => w.Step.File, w => w.Text!.Text);
        session.AddRelation(new StackFiles(FilesState.Drafted, [.. code.Files.Select(f => texts.TryGetValue(f.Name, out string? text) ? f with { Text = text } : f)]));
    }

    /// <summary>Starts the game again once what it is to start from is compiled; whether it shows the document's scenes.</summary>
    public bool Follow(Entity session, ShaderCodeEditor code, SpinePreview spine, bool shows)
    {
        CompileState state = session.GetComponent<CompileState>();
        bool compiled = state.Running is null && state.CompiledVersion == code.Version && !session.Tags.Has<CompileNow>() && spine.Active;
        if (Starts)
        {
            if (!compiled || state.Held is not null)
                return false;
            spine.Run.Reset();
            spine.Widgets.Forget();
            (Starts, _ran) = (false, 0);
        }
        if (!shows || !spine.Active || !game.Looked && !compiled)
            return false;
        // Gone back in time, or started again by something else: it hasn't the edits it had.
        long ran = spine.Run.Ran;
        _rebuild |= ran < _ran;
        _ran = ran;
        game.Update(spine);
        if (game.Strange)
        {
            game.Start(files.Spawned(), runsOn: false);
            Starts = true;
        }
        return !Starts && !_rebuild && !_rebuilds && !game.Lost;
    }
}
