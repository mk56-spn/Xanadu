using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One open text: the shader's own or one of its stack's files (no path), or a library module's.</summary>
internal sealed class Tab(string label, string? path, TextBuffer buffer, TextHistory history, string disk)
{
    public string Label = label;

    /// <summary>The stack file it is, by name; null for a single text or a library module.</summary>
    public string? File;

    /// <summary>
    /// Every problem on this text's own lines: the GPU checks failing now (<see cref="Firing"/>), first as they are
    /// errors of the running code, then the last compile's (<see cref="Compiled"/>). One list, made again when either changes, so the editor can tell it changed by reference.
    /// </summary>
    public List<SlangProblem> Problems { get; private set; } = [];

    public List<SlangProblem> Compiled
    {
        get;
        set => Problems = [.. Firing, .. field = value];
    } = [];

    public List<SlangProblem> Firing
    {
        get;
        set => Problems = [.. field = value, .. Compiled];
    } = [];

    /// <summary>The colour conversions the last compile found on this text's own lines.</summary>
    public List<(ColourConversion Place, string Text)> Conversions = [];
    public readonly string? Path = path;
    public readonly TextBuffer Buffer = buffer;
    public readonly TextHistory History = history;
    public string Disk = disk;
    public int Scroll;
    public bool ReadOnly = path is not null;

    /// <summary>Text the IDE made (the stack's SPIR-V): always read-only, never saved, closed like a module's.</summary>
    public bool Generated;

    /// <summary>Whether a module's text differs from its file, worked out again only when it changes.</summary>
    public bool Dirty
    {
        get
        {
            if (Path is null)
                return false;
            if (_dirtyVersion != Buffer.Version)
            {
                _dirtyVersion = Buffer.Version;
                _dirty = Buffer.Text != Disk;
            }

            return _dirty;
        }
    }

    private int _dirtyVersion = -1;
    private bool _dirty;

    public void Saved()
    {
        Disk = Buffer.Text;
        _dirtyVersion = -1;
    }
}
