using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Rename in the frame-list syntax (Docs/xslang/frame-lists.md §5): a name's every place, wherever the syntax lets it stand.</summary>
[TestFixture]
public sealed class FrameRenameTests
{
    private const string Program = """
        module game;
        using engine.text as text;

        const uint MaxNotes = 64;
        enum Screen { Select, Playing }
        component NoteTime { float time; float hold; }
        component Lane { uint lane; }
        tag Missed;
        event Judged[MaxNotes] { Entity note; uint grade; }
        prefab Sprite { Target(0); DrawOrder(1); }
        prefab Note : Sprite { NoteTime; Lane(0); tint(1); }
        [Scratch] singleton Counts { uint totals[4]; }
        singleton Play { float now; uint combo; Screen screen; uint songs = MaxNotes; }
        singleton Field : Note { DrawOrder(0); }

        NoteTime tint(uint k) { return NoteTime(float(k), 0); }
        bool Ended() { return Play.now > 10; }
        bool Next() { Play.combo++; return Play.combo > 3; }

        void Frame()
        {
            switch (Play.screen) {
                case Screen.Select: Pick(); break;
                case Screen.Playing: Playing(); break;
            }
            if (Ended() && Count<Missed>() > 2) Finish();
            if (Next()) Finish();
            for (uint d = 0; d < 4; d++) { Tally(d); }
            text.Layout();
        }

        void Playing() { Judge(); MissPassed(); CountGrades(); }
        void Pick() { cmd.Spawn(Note, Lane(2), NoteTime(1, 0)); }
        void Judge(Entity e, Lane lane, ref NoteTime when, !Missed) { if (when.time < Play.now) cmd.Emit(Judged(e, lane.lane)); }
        [Where(Lane == 2)] void MissPassed(Entity e, Note n) { if (n.time < Play.now) cmd.Set(e, Missed, n.hold > 0); }
        void CountGrades(Judged j) { if (j.grade == 0) Play.combo = max(Play.combo, 1); }
        [Threads(MaxNotes)] void Tally(uint i, uint round) { Counts.totals[round] += i; }
        void Finish(Note n, Judged[] grades) { for (uint k = 0; k < grades.count; k++) Play.combo += grades[k].grade + Field.lane; }
        [Blend(Add)] colour NoteLook(in Lane l, Note n, Pixel px) { return float4(px.uv, n.time, l.lane); }
        """;

    /// <summary>The program after the name at <paramref name="at"/> (its <paramref name="nth"/> whole-word place) is renamed.</summary>
    private static string Renamed(string at, string to, int nth = 0)
    {
        string[] lines = Program.Split('\n');
        (int line, int column) = Places(lines, at)[nth];
        var found = SlangRename.Find(lines, line, column);
        Assert.That(found, Is.Not.Null, $"'{at}' at {line + 1}:{column + 1} is a name the program declares");
        foreach ((int l, int c) in found!.Value.Places.OrderDescending())
        {
            Assert.That(lines[l].AsSpan(c).StartsWith(at), Is.True, $"{l + 1}:{c + 1} says {at}");
            lines[l] = lines[l][..c] + to + lines[l][(c + at.Length)..];
        }
        return string.Join('\n', lines);
    }

    private static List<(int Line, int Column)> Places(string[] lines, string word)
    {
        List<(int, int)> places = [];
        for (int l = 0; l < lines.Length; l++)
            for (int c = lines[l].IndexOf(word, StringComparison.Ordinal); c >= 0; c = lines[l].IndexOf(word, c + 1, StringComparison.Ordinal))
                if ((c == 0 || !Word(lines[l][c - 1])) && (c + word.Length == lines[l].Length || !Word(lines[l][c + word.Length])))
                    places.Add((l, c));
        return places;
        static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';
    }

    /// <summary>Names with one meaning in the program: renaming one from any of its places changes them all.</summary>
    [TestCase("MaxNotes"), TestCase("Screen"), TestCase("Select"), TestCase("NoteTime"), TestCase("Lane"), TestCase("Missed"), TestCase("Judged"),
     TestCase("Note"), TestCase("Sprite"), TestCase("Counts"), TestCase("Play"), TestCase("Field"), TestCase("tint"), TestCase("Ended"), TestCase("Next"),
     TestCase("Pick"), TestCase("Judge"), TestCase("MissPassed"), TestCase("CountGrades"), TestCase("Tally"), TestCase("Finish"),
     TestCase("combo"), TestCase("now"), TestCase("screen"), TestCase("totals"), TestCase("time"), TestCase("hold"), TestCase("grade"),
     TestCase("when"), TestCase("grades"), TestCase("round"), TestCase("d"), TestCase("j"), TestCase("l"), TestCase("px")]
    public void EveryPlaceOfANameIsRenamed(string name)
    {
        List<(int Line, int Column)> places = Places(Program.Split('\n'), name);
        string want = string.Join('\n', Replaced(Program.Split('\n'), places, name));
        Assert.Multiple(() =>
        {
            for (int k = 0; k < places.Count; k++)
                Assert.That(Renamed(name, "Zed", k), Is.EqualTo(want), $"from place {k}, {places[k].Line + 1}:{places[k].Column + 1}");
        });
    }

    private static string[] Replaced(string[] lines, List<(int Line, int Column)> places, string name)
    {
        foreach ((int l, int c) in places.OrderDescending())
            lines[l] = lines[l][..c] + "Zed" + lines[l][(c + name.Length)..];
        return lines;
    }

    [Test]
    public void AFieldAndAParameterOfOneNameAreApart()
    {
        // `lane` is Lane's field, and Judge's parameter.
        Assert.That(Renamed("lane", "Zed"), Does.Contain("component Lane { uint Zed; }").And.Contain("Lane lane, ref").And.Contain("Judged(e, lane.Zed)").And.Contain("Field.Zed").And.Contain("l.Zed"));
        Assert.That(Renamed("lane", "Zed", 1), Does.Contain("component Lane { uint lane; }").And.Contain("Lane Zed, ref").And.Contain("Judged(e, Zed.lane)").And.Contain("Field.lane"));
        // `Playing` is a case and a list.
        Assert.That(Renamed("Playing", "Zed"), Does.Contain("Select, Zed }").And.Contain("case Screen.Zed: Playing();").And.Contain("void Playing()"));
        Assert.That(Renamed("Playing", "Zed", 2), Does.Contain("Select, Playing }").And.Contain("case Screen.Playing: Zed();").And.Contain("void Zed()"));
    }
}
