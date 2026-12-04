using System.Collections.Generic;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

// What the panels ask of a session's texts, emitted on the session and handled by its editor.

/// <summary>Put the caret on the declaration of that name, in the stack's file that has it, with the keys.</summary>
internal readonly record struct GoToDeclaration(string Name);

/// <summary>Open the stack's file Slang labels <c>Label</c> on <c>Line</c> (from 1), with the keys.</summary>
internal readonly record struct GoToPlace(string Label, int Line);

/// <summary>The GPU checks failing now, shown as problems on their lines beside the compile's; empty clears them.</summary>
internal readonly record struct ChecksFailing(IReadOnlyList<FailedCheck> Failed);

/// <summary>The watched values, shown inline beside the declarations they belong to.</summary>
internal readonly record struct WatchedValues(IReadOnlyDictionary<string, string> Values);

/// <summary>The GPU timings, shown right-aligned beside each pass's declaration and each lap.</summary>
internal readonly record struct PerfNotes(PerfTracker Perf);

/// <summary>Put the caret on a place (from 0) in the stack's file <c>File</c> (null: the text shown), or in a library module, with the keys.</summary>
internal readonly record struct GoToText(string? File, int Line, int Column, LibraryPlace? Module = null);
