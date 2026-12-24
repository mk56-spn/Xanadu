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

    /// <summary>
    /// How often the game was started again because it had lost something, since the last edit. A game that goes on losing it
    /// isn't helped by more of that.
    /// </summary>
    private int _tries;
    private const int MostTries = 2;

    /// <summary>What the game is waited for to do; null when it goes on as it is.</summary>
    public string? Waits { get; private set; }

    /// <summary>Why the game doesn't have what the scenes have, and won't by itself; null when it has.</summary>
    public string? Trouble => !game.Lost || _tries < MostTries ? null
        : game.Looked ? "The game took no edits. They are kept: Save writes them" : "The game shows no widgets: does it spawn this scene?";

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
    public void Rebuild() => (_rebuild, _tries) = (true, 0);
    public void Edited() => (_editedAt, _undrafted, _tries) = (Environment.TickCount64, true, 0);

    /// <summary>The document is let go of, and what was to be done with it.</summary>
    public void Drop() => (_save, _rebuild, _saves, _rebuilds, _undrafted) = (false, false, false, false, false);

    /// <summary>The document started again from the texts: a SAVE asked for still stands.</summary>
    public void Restarted() => (_rebuild, _saves, _rebuilds, _ran, _tries) = (false, false, false, 0, 0);

    /// <summary>
    /// Has the source written while something wants it: a SAVE, the game to start again, or a pause, for the journal of
    /// unsaved edits. What is edited meanwhile is for the next time.
    /// </summary>
    public void Write(Entity session, ShaderCodeEditor code)
    {
        SceneDocument document = files.Document!;
        if (game.Lost && !Starts && !_rebuild && !_rebuilds && _tries < MostTries)
            (_rebuild, _tries) = (true, _tries + 1);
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

    /// <summary>
    /// Starts the game again once what it is to start from is compiled; whether it shows the document's scenes. While it
    /// doesn't, <see cref="Waits"/> says for what.
    /// </summary>
    public bool Follow(Entity session, ShaderCodeEditor code, SpinePreview spine, bool shows)
    {
        Waits = Next(session, code, spine, shows);
        return Waits is null && !game.Lost;
    }

    private string? Next(Entity session, ShaderCodeEditor code, SpinePreview spine, bool shows)
    {
        CompileState state = session.GetComponent<CompileState>();
        bool compiled = state.Running is null && state.CompiledVersion == code.Version && !session.Tags.Has<CompileNow>() && spine.Active;
        string compiles = state.Doing ?? "Compiling";
        if (Starts)
        {
            if (!compiled)
                return compiles;
            if (state.Held is not null)
                return "Showing what was compiled";
            spine.Run.Reset();
            spine.Widgets.Forget();
            (Starts, _ran) = (false, 0);
        }
        if (!shows || !spine.Active || !game.Looked && !compiled)
            return compiles;
        if (spine.Fault is not null)
            return "The game stopped: Reset starts it again";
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
        return Starts ? "Starting the game again"
            : _rebuild || _rebuilds ? "Writing the edits into the code"
            : !game.Looked && !game.Lost ? "Finding the widgets" : null;
    }
}
