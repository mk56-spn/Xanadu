using System;
using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using XSlang.Frames;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The IDE's Spine builds: which code is a Spine module, and compiling a stack's files into a plan with its loops
/// guarded and the pick in (<see cref="SpinePick"/>), its scalars as the VALUES panel's sliders.
/// </summary>
internal static class SpineBuild
{
    /// <summary>True when <paramref name="label"/> or <paramref name="source"/> is a 3-Doll Spine module.</summary>
    public static bool IsSpine(string label, string source)
    {
        if (label.Contains("Spine/", StringComparison.OrdinalIgnoreCase)
            || label.Contains("Spine\\", StringComparison.OrdinalIgnoreCase))
            return true;

        if (source.Contains("import xanadu;", StringComparison.Ordinal))
            return false;

        foreach (string line in source.Split('\n'))
        {
            string t = line.TrimStart();
            if (t.StartsWith("component ", StringComparison.Ordinal)
                || t.StartsWith("public component ", StringComparison.Ordinal)
                || t.StartsWith("tag ", StringComparison.Ordinal)
                || t.StartsWith("public tag ", StringComparison.Ordinal)
                || t.StartsWith("pool ", StringComparison.Ordinal)
                || t.StartsWith("module ", StringComparison.Ordinal)
                || t.StartsWith("prefab ", StringComparison.Ordinal)
                || t.StartsWith("singleton ", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>The plan alone. The IDE's builds guard their loops: one that never ends is a problem on its line, not a lost device.</summary>
    public static SpinePlan Plan(string label, string source, SpineInstrumentation? instrumentation = null)
    {
        SpineBackend.LibraryPath ??= GamePaths.Full("Assets/Shaders/Library");
        List<(string Label, string Text)> files = Files(label, source);
        // The UI section adds the palette's widgets to the running world, so a build of a scene of widgets can spawn each.
        if (files.Exists(f => SceneEdit.Prefix(f.Text, "ui.ui2d") is not null && SceneBlocks.Any(f.Text)))
            files.Add((ScenePalette.Module.Replace('.', '/') + ".xs", ScenePalette.Source));
        return SpineBackend.CompileFrames(SpineModules.ResolveImports(files, GamePaths.Full("Assets/Shaders/Spine")), instrumentation, watch: true);
    }

    public static PreviewBuild Compile(string label, string source, SpineInstrumentation? instrumentation = null)
    {
        SpinePlan plan = Plan(label, source, instrumentation);
        ShaderParam[] parms =
        [
            .. plan.Scalars.Where(s => !SpinePick.Owns(s.Name) && !SpineKindRows.Owns(s.Name) && !SpineTimeline.Owns(s.Name)).Select(s => new ShaderParam(
                s.Name, s.Offset, s.Size,
                IsInt: s.Type.StartsWith("uint", StringComparison.Ordinal) || s.Type.StartsWith("int", StringComparison.Ordinal),
                Default: s.Default,
                IsUnsigned: s.Type.StartsWith("uint", StringComparison.Ordinal))
            {
                Options = s.Options,
            })
        ];
        return new PreviewBuild(plan, parms) { Warnings = plan.Warnings };
    }

    /// <summary>
    /// The stack's files as the joined source carries them (<see cref="ShaderStack.Join"/> marks each with
    /// <c>#line 1 "label"</c>), its stand-in shade left out: each compiles as its own module, so an open file stands in
    /// for the copy on disk that another one uses.
    /// </summary>
    private static List<(string Label, string Text)> Files(string label, string source)
    {
        List<(string Label, int Line)> marks = SlangShaders.LineMarks(source);
        if (marks.Count == 0)
            return [(label, source)];
        string[] lines = source.ReplaceLineEndings("\n").Split('\n');
        var files = new List<(string Label, string Text)>();
        for (int m = 0; m < marks.Count; m++)
        {
            int from = marks[m].Line - 1, to = m + 1 < marks.Count ? marks[m + 1].Line - 2 : lines.Length;
            if (!marks[m].Label.EndsWith("(no shade)", StringComparison.Ordinal))
                files.Add((marks[m].Label, string.Join('\n', lines[from..to])));
        }

        return files;
    }
}
