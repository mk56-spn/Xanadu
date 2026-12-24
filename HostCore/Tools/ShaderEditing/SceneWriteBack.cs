using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Friflo.Engine.ECS;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using XSlang.Frames;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A field INSPECT set on an entity a <c>scene</c> spawned, while the UI section edits the scenes: whose it is, the
/// component's fields and which of them, and the value, as a world edit takes it (<see cref="SpineEdit.Value"/>) and as numbers.
/// </summary>
internal readonly record struct SceneFieldSet(string Scene, uint Number, uint Shape, string Component, IReadOnlyList<string> Fields, int Field, Vector4 Value, IReadOnlyList<double> Numbers)
{
    /// <summary>The set of a picked entity's field; null for one no scene spawned.</summary>
    public static SceneFieldSet? Of(SpinePicked picked, string component, string field, Vector4 words)
    {
        if (SceneWriteBack.SceneOf(picked) is not var (scene, number, shape))
            return null;
        IReadOnlyList<SpinePickedField> fields = picked.Components.First(c => c.Name == component).Fields;
        int at = fields.ToList().FindIndex(f => f.Name == field);
        double[] value = new double[fields[at].Numbers.Length];
        for (int k = 0; k < value.Length; k++)
            value[k] = !fields[at].Whole ? words[k]
                : fields[at].Signed ? BitConverter.SingleToInt32Bits(words[k]) : BitConverter.SingleToUInt32Bits(words[k]);
        return new SceneFieldSet(scene, (uint)number, shape, component, [.. fields.Select(f => f.Name)], at, new Vector4(N(0), N(1), N(2), N(3)), value);

        float N(int k) => k < value.Length ? (float)value[k] : 0f;
    }
}

/// <summary>
/// An INSPECT edit of an entity a <c>scene</c> spawned, written into that scene's source (<see cref="SceneSource"/>). The
/// world has the value already; this makes it stay. One undo step in the code, and the bar says where it went or why not.
/// While the UI section shows it is a step of the section's instead (<see cref="SceneFieldSet"/>).
/// </summary>
internal static class SceneWriteBack
{
    /// <summary>Writes a finished edit; nothing when the entity isn't a scene's.</summary>
    public static void Write(Entity session, SpinePicked picked, string component, string field, Vector4 words)
    {
        if (SceneOf(picked) is not var (scene, _, _))
            return;
        foreach (Entity file in Texts.StackFiles(session))
        {
            TextBuffer buffer = Texts.Buffer(file);
            if (!Holds(buffer.Text, scene))
                continue;
            SceneWrite write = Written(buffer.Text, picked, component, field, words);
            string place = $"{Texts.Label(file)} line {write.Line}";
            if (write.Text is not { } text)
            {
                Say(session, $"not in the source: {write.Refused} ({place})", UiRole.Warn);
                return;
            }

            TextHistory history = Texts.History(file);
            history.Hold();
            Put(buffer, text);
            history.LetGo();
            Say(session, $"{Bare(component)}.{field} written to {place}", UiRole.Good);
            return;
        }

        Say(session, $"not in the source: scene {scene} isn't in the open stack's files", UiRole.Warn);
    }

    /// <summary>Whether a component is the number a scene gives its entities, which INSPECT doesn't show.</summary>
    internal static bool IsNumber(string component) => Bare(component).StartsWith(SceneBlocks.NumberPrefix, StringComparison.Ordinal);

    /// <summary>The scene an entity was spawned from, its number there, and the scene's shape then; null for any other entity.</summary>
    internal static (string Scene, int Number, uint Shape)? SceneOf(SpinePicked picked)
    {
        foreach ((string name, IReadOnlyList<SpinePickedField> fields) in picked.Components)
            if (IsNumber(name) && fields is [var number, var shape])
                return (Bare(name)[SceneBlocks.NumberPrefix.Length..], (int)number.Numbers[0], (uint)shape.Numbers[0]);
        return null;
    }

    /// <summary>The text with the field set, <paramref name="words"/> holding whole numbers by their bits as an edit does.</summary>
    internal static SceneWrite Written(string text, SpinePicked picked, string component, string field, Vector4 words)
    {
        SceneFieldSet set = SceneFieldSet.Of(picked, component, field, words)!.Value;
        return SceneSource.Set(text, set.Scene, (int)set.Number, set.Shape, Bare(component), set.Fields, set.Field, [.. set.Numbers]);
    }

    /// <summary>Puts <paramref name="text"/> in where it differs, line by line, so the caret and the folds stay where they are.</summary>
    internal static void Put(TextBuffer buffer, string text)
    {
        string[] lines = text.Split('\n');
        for (int line = 0; line < lines.Length; line++)
        {
            string old = buffer.Lines[line], now = lines[line];
            if (old == now)
                continue;
            int most = Math.Min(old.Length, now.Length), from = 0, tail = 0;
            while (from < most && old[from] == now[from])
                from++;
            while (tail < most - from && old[^(tail + 1)] == now[^(tail + 1)])
                tail++;
            buffer.Edit(line, from, old.Length - tail, now[from..^tail]);
        }
    }

    private static bool Holds(string text, string scene) =>
        text.Contains($"scene {scene}", StringComparison.Ordinal) && FrameParser.ParseFile(scene, text, []).Items.OfType<SceneBlockItem>().Any(s => s.Name == scene);

    /// <summary>A kind's own name, without the module's a plan may put before it.</summary>
    private static string Bare(string name) => name[(name.LastIndexOf('.') + 1)..];

    private static void Say(Entity session, string words, Color colour) => session.AddComponent(new CompileStatus(words, colour));
}
