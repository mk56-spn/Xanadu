using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>The frame-list syntax read whole (Docs/xslang/frame-lists.md §5): what each function is and what each system runs over.</summary>
public sealed class FrameProgramTests
{
    /// <summary>A VSRG launcher's frame in small (§3): screens in a switch, systems of every shape, a look and a helper.</summary>
    private const string Launcher = """
        module launcher;

        enum Screen { Choose, Play, Results };
        enum Judgement { Marvelous, Great, Miss };

        component Lane { uint index; }
        component NoteTime { float time; }
        component DrawOrder { uint order; }
        tag Fullscreen;
        relation Buff by key { uint key; float left; }
        event Press { Entity lane; float time; }
        event Judged { Entity note; Judgement j; }

        singleton Game { Screen screen; }
        singleton Play { float time; uint combo; uint marvelous; uint missed; uint counts[4] = { 0, 0, 0, 0 }; }
        singleton Music { float heard; }
        prefab Sprite { DrawOrder(0); }
        prefab Note : Sprite { NoteTime; Lane; }
        singleton Playfield : Sprite { Fullscreen; DrawOrder(1); }

        void Frame(Game game)
        {
            switch (game.screen) {
                case Screen.Choose:  Choose();  break;
                case Screen.Play:    Play();    break;
                case Screen.Results: Results(); break;
            }
        }

        void Choose() { PickSong(); }
        void Results() { ShowCounts(); }

        void Play()
        {
            FollowSong();            // song time from the music being heard
            JudgePresses();
            MissPassed();
            CountJudgements();
            TickBuffs();
            for (uint d = 0; d < 4; d++) { Scan(d); }
            if (SongEnded()) ShowResults(); else { }
        }

        void PickSong(Game game) { game.screen = Screen.Play; }
        void ShowCounts(Play play) { play.combo = 0u; }
        void FollowSong(Play play, Music music) { play.time = music.heard; }
        void JudgePresses(Entity e, Lane l, Press[] presses, Play play) { if (presses[0].time < judgeWindow(1u)) { play.combo++; cmd.Emit(Judged(e, Judgement.Great)); } }
        void MissPassed(Entity e, Note n, Play play, !Fullscreen) { if (n.time < play.time) play.missed++; }
        void CountJudgements(Judged j, Play play) { if (j.j == Judgement.Marvelous) play.marvelous++; }
        void TickBuffs(ref Buff b, Entity owner) { b.left -= 1.0; }
        [Threads(64)] void Scan(uint i, uint digit) { }
        bool SongEnded(Play play) { return play.time > 100.0; }
        void ShowResults(Game game) { game.screen = Screen.Results; }
        float4 TapLook(Note n, Pixel px) { return float4(1.0, 1.0, 1.0, 1.0); }
        float judgeWindow(uint k) { return 0.0225 * float(k + 1u); }
        """;

    internal static FrameProgram Read(params string[] files) =>
        FrameProgram.Of(files.Select((text, k) => ($"m{k}.xs", text)));

    private static FrameFunction Function(FrameProgram program, string name) => program.Functions.Single(f => f.Name == name);

    [Test]
    public void TheLauncherReadsWithoutProblems()
    {
        FrameProgram program = Read(Launcher);
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        Assert.That(program.Frame?.Name, Is.EqualTo("Frame"));
    }

    [Test]
    public void EachFunctionIsAListASystemALookOrAHelper()
    {
        FrameProgram program = Read(Launcher);
        Dictionary<string, FunctionRole> roles = program.Functions.ToDictionary(f => f.Name, f => f.Role);
        Assert.That(roles.Where(r => r.Value == FunctionRole.List).Select(r => r.Key), Is.EquivalentTo(new[] { "Frame", "Choose", "Results", "Play" }));
        Assert.That(roles["TapLook"], Is.EqualTo(FunctionRole.Look));
        Assert.That(roles["judgeWindow"], Is.EqualTo(FunctionRole.Helper));
        Assert.That(roles.Where(r => r.Value == FunctionRole.System).Select(r => r.Key), Is.EquivalentTo(new[]
        {
            "PickSong", "ShowCounts", "FollowSong", "JudgePresses", "MissPassed", "CountJudgements", "TickBuffs", "Scan", "SongEnded", "ShowResults",
        }));
    }

    [Test]
    public void ParametersSayWhatASystemRunsOver()
    {
        FrameProgram program = Read(Launcher);
        Runs RunsOf(string name) => Function(program, name).Shape!.Runs;
        Assert.That(RunsOf("FollowSong"), Is.EqualTo(Runs.Once));
        Assert.That(RunsOf("JudgePresses"), Is.EqualTo(Runs.Entities));
        Assert.That(RunsOf("MissPassed"), Is.EqualTo(Runs.Entities));
        Assert.That(RunsOf("CountJudgements"), Is.EqualTo(Runs.Events));
        Assert.That(RunsOf("TickBuffs"), Is.EqualTo(Runs.Relations));
        Assert.That(RunsOf("Scan"), Is.EqualTo(Runs.Threads));
        Assert.That(RunsOf("TapLook"), Is.EqualTo(Runs.Pixels));

        ParamRole[] Roles(string name) => [.. Function(program, name).Shape!.Params.Select(p => p.Role)];
        Assert.That(Roles("JudgePresses"), Is.EqualTo(new[] { ParamRole.Entity, ParamRole.Read, ParamRole.Events, ParamRole.Singleton }));
        Assert.That(Roles("MissPassed"), Is.EqualTo(new[] { ParamRole.Entity, ParamRole.MadeFrom, ParamRole.Singleton, ParamRole.Without }));
        Assert.That(Roles("TickBuffs"), Is.EqualTo(new[] { ParamRole.Relation, ParamRole.Owner }));
        Assert.That(Roles("Scan"), Is.EqualTo(new[] { ParamRole.Thread, ParamRole.Passed }));
        Assert.That(Function(program, "Scan").Shape!.Count, Is.EqualTo("64"));
    }

    [Test]
    public void CommandsNameWhatTheySend()
    {
        FrameProgram program = Read(Launcher);
        int line = Launcher.Split('\n').ToList().FindIndex(l => l.Contains("void JudgePresses")) + 1;
        FrameCommand sent = Function(program, "JudgePresses").Commands.Single();
        Assert.That((sent.Verb, sent.Arguments.Single().Type, sent.Line), Is.EqualTo(("Emit", "Judged", line)));
        Assert.That(Function(program, "MissPassed").Commands, Is.Empty);
    }

    [Test]
    public void AListsStatementsAreKeptInOrder()
    {
        FrameProgram program = Read(Launcher);
        ListBody play = Function(program, "Play").Item.List!;
        Assert.That(play.Calls.Select(c => c.Name), Is.EqualTo(new[]
        {
            "FollowSong", "JudgePresses", "MissPassed", "CountJudgements", "TickBuffs", "Scan", "SongEnded", "ShowResults",
        }));
        var loop = play.Statements.OfType<ForStatement>().Single();
        Assert.That((loop.Counter, loop.From, loop.Limit), Is.EqualTo(("d", "0", "4")));
        var frame = (SwitchStatement)Function(program, "Frame").Item.List!.Statements[0];
        Assert.That(frame.Cases.Select(c => c.Labels.Single()), Is.EqualTo(new[] { "Screen.Choose", "Screen.Play", "Screen.Results" }));
    }

    [Test]
    public void SingletonsAndPrefabsKeepTheirFieldsAndMembers()
    {
        XsFile file = FrameParser.ParseFile("t.xs", Launcher);
        SingletonItem play = file.Items.OfType<SingletonItem>().Single(s => s.Name == "Play");
        Assert.That(play.Fields.Select(f => f.Name), Is.EqualTo(new[] { "time", "combo", "marvelous", "missed", "counts" }));
        Assert.That(play.Fields[^1].Size, Is.EqualTo("4"));
        Assert.That(play.Fields[^1].Initial, Does.StartWith("{"));
        SingletonItem field = file.Items.OfType<SingletonItem>().Single(s => s.Name == "Playfield");
        Assert.That((field.Base, field.Members.Select(m => m.Type)), Is.EqualTo(("Sprite", new[] { "Fullscreen", "DrawOrder" })));
        PrefabItem note = file.Items.OfType<PrefabItem>().Single(p => p.Name == "Note");
        Assert.That(note.Base, Is.EqualTo("Sprite"));
        Assert.That(note.Members.Select(m => m.Arguments), Has.All.Null);
    }

    [Test]
    public void ALibrarysListsAreCalledThroughItsAlias()
    {
        const string text = """
            module text;
            component Text { uint glyphs; }
            void Shape(ref Text t) { t.glyphs = 1u; }
            /// Every Text changed this frame has its glyphs.
            public void Layout() { Shape(); }
            """;
        const string game = """
            module game;
            use text as text;
            void Frame() { text.Layout(); }
            """;
        FrameProgram program = Read(text, game);
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        Assert.That(Function(program, "Layout").CalledByLists.Single().Name, Is.EqualTo("Frame"));
        Assert.That(Function(program, "Shape").Role, Is.EqualTo(FunctionRole.System));
    }

    [Test]
    public void CountedSystemsAndBuiltInStreamsHaveTheirShapes()
    {
        FrameProgram program = Read("""
            component Health { int hp; }
            component Team { uint id; }
            singleton Counts { uint spawned; }
            void Frame() { Scan(); Born(); Hurt(); }
            [Groups(4, 64)] void Scan(uint group, uint thread) { }
            void Born(Spawned s, Counts c) { c.spawned++; }
            [Where(Team == 2)] void Hurt(ref Health h) { h.hp -= 1; }
            """);
        Assert.That(program.Problems.Select(p => p.Message), Is.Empty);
        SystemShape scan = Function(program, "Scan").Shape!;
        Assert.That((scan.Runs, scan.Count, scan.GroupSize), Is.EqualTo((Runs.Groups, "4", "64")));
        Assert.That(Function(program, "Born").Shape!.Runs, Is.EqualTo(Runs.Events));
        Assert.That(Function(program, "Hurt").Shape!.Where, Is.EqualTo("Team == 2"));
    }
}
