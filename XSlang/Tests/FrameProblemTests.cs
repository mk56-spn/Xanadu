using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>What the frame-list syntax refuses (Docs/xslang/frame-lists.md §5–§6), each with the words that say why.</summary>
public sealed class FrameProblemTests
{
    private const string World = """
        component Health { int hp; }
        component Lane { uint index; }
        tag Frozen;
        event Hit { Entity target; int damage; }
        event Tick { uint frame; }
        enum Mode { A, B };
        singleton Game { Mode mode; uint n; }
        """;

    /// <summary>The problems with <paramref name="files"/>, the first of them written after <see cref="World"/>.</summary>
    private static string[] Problems(params string[] files) =>
        [.. FrameProgramTests.Read([World + "\n" + files[0], .. files[1..]]).Problems.Select(p => p.Problem)];

    private static void Refuses(string source, string words) =>
        Assert.That(Problems(source), Has.Some.Contains(words), $"no problem says '{words}'");

    [Test]
    public void AThreadedSystemIsCalledByAListAlone() =>
        Refuses("void Start() { cmd.Spawn(Health(1.0)); Fill(0); }\n[Threads(8)] void Fill(uint i) { }\nvoid Frame() { }", "so only a list can call it, and m0.Start");

    [Test]
    public void TheOldSystemSyntaxNamesWhatReplacedIt()
    {
        Refuses("system heal once { }", "a system is now a function a list calls");
        Refuses("list uint made[4];", "a singleton's array field");
        Refuses("use lib.play as play;", "a module is named with 'using");
        Refuses("when Game.n > 0 { }", "conditions are written in a list");
        Refuses("present(shown);", "a library's systems run when a list calls one of its lists");
    }

    [Test]
    public void OnlyHelpersWithOtherParametersShareAName()
    {
        const string Heal = "void Frame() { Heal(); }  void Heal(ref Health h) { h.hp += more(1) + more(1.5); }  ";
        Assert.That(Problems(Heal + "int more(int n) { return n; }  int more(float n) { return int(n); }"), Is.Empty);
        Refuses(Heal + "int more(int n) { return n; }  int more(int other) { return other; }", "more is declared twice");
        Refuses(Heal + "int more(int n) { return n; }  int more(float n) { return 1; }  void Heal(ref Lane l) { l.index++; }", "only helpers may share a name");
        Refuses(Heal + "int more(int n) { return n; }  public int more(float n) { return 1; }", "all public or none is");
    }

    [Test]
    public void AnyOfTheHelpersOfANameMayWriteWhatItIsGiven() => Refuses(
        "void Frame() { Heal(); }  void Heal(in Health h) { grow(h, 1); }  void grow(Health h) { }  void grow(inout Health h, int by) { h.hp += by; }",
        "h is only read");

    [Test]
    public void FrameHoldsOnlyListStatements() =>
        Refuses("void Frame() { Game.n = 1u; Heal(); }  void Heal(ref Health h) { h.hp++; }", "Frame is a list: 'Game.n = 1u;' is not a call");

    [Test]
    public void AListsForCountsToALiteral() =>
        Refuses("void Frame() { for (uint d = 0; d < Game.n; d++) Heal(d); }  void Heal(ref Health h, uint d) { }", "counts to a literal");

    [Test]
    public void AFunctionIsASystemOrAHelperNotBoth() => Refuses("""
        void Frame() { Heal(); }
        void Heal(ref Health h) { h.hp++; }
        void Twice(ref Health h) { Heal(h); }
        """, "is a system to");

    [Test]
    public void ASystemNoListCallsIsAnError() =>
        Refuses("void Frame() { } void Heal(ref Health h) { h.hp++; }", "no list calls it");

    [Test]
    public void AListNoListCallsIsAnError() => Refuses("""
        void Frame() { }
        void Stray() { Heal(); }
        void Heal(ref Health h) { h.hp++; }
        """, "list Stray never runs");

    [Test]
    public void AConditionCallsAtMostOneSystem() => Refuses("""
        void Frame() { if (A() && B()) Heal(); }
        bool A() { return Game.n++ > 0u; }
        bool B() { return Game.n++ > 1u; }
        void Heal(ref Health h) { h.hp++; }
        """, "a condition calls at most one system");

    [Test]
    public void AConditionTestsWhatASystemReturns() => Refuses("""
        void Frame() { if (Heal()) Heal(); }
        void Heal(ref Health h) { h.hp++; }
        """, "returns nothing to test");

    [Test]
    public void AListPassesOnlyACounterOrALiteral()
    {
        const string scan = "[Threads(64)] void Scan(uint i, uint digit) { }";
        Refuses($"void Frame() {{ Scan(Game.n); }} {scan}", "only a loop counter or a literal");
        Refuses($"void Frame() {{ Scan(); }} {scan}", "takes 1 number from its list (digit), not 0");
        Refuses("void Frame() { Heal(1u); } void Heal(ref Health h) { }", "call it with nothing");
        Assert.That(Problems($"void Frame() {{ for (uint d = 0; d < 4; d++) Scan(d); Scan(3u); }} {scan}"), Is.Empty);
    }

    [Test]
    public void ParametersMustBeKindsASystemTakes()
    {
        Refuses("void Frame() { A(); } void A(Frozen f) { }", "tag Frozen holds nothing");
        Refuses("void Frame() { A(); } void A(Nothing n) { }", "no component, tag, event, relation or prefab is called Nothing");
        Refuses("void Frame() { A(); } void A(Tick[] ticks, Lane l) { }", "Tick's first field is not an Entity");
        Refuses("void Frame() { A(); } void A(Hit h, ref Health hp) { }", "reach entities through the event's fields");
        Refuses("void Frame() { A(); } void A(!Game g) { }", "singleton Game is reached by its name");
        Refuses("void Frame() { A(); } void A(Entity e) { }", "name a component, tag or prefab they have");
    }

    [Test]
    public void OnlyARunOnceSystemReturnsAnEnum()
    {
        Refuses("void Frame() { switch (Pick()) { default: break; } } Mode Pick(ref Health h) { return Mode.A; }", "only a system that runs once returns an enum");
        Assert.That(Problems("void Frame() { switch (Pick()) { default: break; } } Mode Pick() { return Game.mode; }"), Is.Empty);
    }

    [Test]
    public void ALookIsNotCalled() => Refuses("""
        void Frame() { Draw(); }
        float4 Draw(Lane l, Pixel px) { return float4(1.0, 1.0, 1.0, 1.0); }
        """, "a look isn't called");

    [Test]
    public void SettingsGoWhereTheyMean()
    {
        Refuses("void Frame() { A(); } [Where(Lane == 1)] void A() { }", "only a system over entities takes it");
        Refuses("void Frame() { A(); } [Opaque] void A(ref Health h) { }", "[Opaque] is not a system's setting");
        Refuses("void Frame() { A(); } [Threads(8)] [Groups(2, 4)] void A(uint g, uint t) { }", "write one");
        Refuses("void Frame() { A(); } [Threads(8)] void A() { }", "gives its first parameter the thread's number");
    }

    [Test]
    public void ASingletonHoldsFieldsOrMembersNotBoth()
    {
        Refuses("singleton Odd { uint n; Frozen; }", "either its own fields or");
        Refuses("prefab Bad { uint n; }", "holds components and tags, not fields");
        Refuses("[Scratch] singleton Empty : Base { }", "it holds fields");
    }

    [Test]
    public void AWorldHasOneFrame() =>
        Assert.That(Problems("void Frame() { }", "module other; void Frame() { }"), Has.Some.Contains("a world has one"));

    [Test]
    public void ALibrarysListIsNamedThroughItsAlias() => Assert.That(Problems("""
        module lib;
        component Glyph { uint n; }
        void Shape(ref Glyph g) { }
        public void Layout() { Shape(); }
        """, """
        module game;
        using lib;
        void Frame() { Layout(); }
        """), Has.Some.Contains("a list names another module's lists through its alias"));

    [Test]
    public void ALibrarysListIsReachedOnlyWhenPublic() => Assert.That(Problems("""
        module lib;
        component Glyph { uint n; }
        void Shape(ref Glyph g) { }
        void Layout() { Shape(); }
        """, """
        module game;
        using lib as lib;
        void Frame() { lib.Layout(); }
        """), Has.Some.Contains("lib.Layout is not a system or list that lib makes public"));

    [TestCase("lib.hidden(1u)", "hidden is lib's own: it isn't public")]
    [TestCase("lib.Secret", "Secret is lib's own: it isn't public")]
    public void AnAliasReachesWhatIsPublic(string code, string problem) => Assert.That(Problems("""
        module lib;
        const uint Secret = 9u;
        uint hidden(uint n) { return n + 1u; }
        public uint shown(uint n) { return n + 2u; }
        """, $$"""
        module game;
        using lib as lib;
        singleton Game { uint n; }
        void Frame() { Count(); }
        void Count() { Game.n = {{code}}; }
        """), Has.Some.Contains(problem));

    [TestCase("''", "an empty character literal holds nothing")]
    [TestCase("'ab'", "a character literal holds one character, and this is 2")]
    [TestCase("\"\\q\"", "is not an escape")]
    [TestCase("\"0123456789012345678901234567890123456789012345678901234567890123456789\"", "a string holds 64 characters, and this is 70")]
    public void AStringThatCantBeHeldIsRefused(string literal, string problem) => Assert.That(Problems($$"""
        module game;
        singleton Game { uint n; }
        uint size(Characters s) { return s.count; }
        void Frame() { Count(); }
        void Count() { Game.n = size({{literal}}); }
        """), Has.Some.Contains(problem));

    [Test]
    public void EmptyStringsAndCharacterLiteralsAreAccepted()
    {
        XSlang.Compiler.CompileResult result = FrameCompiler.CompileFrontEnd([("game.xs", """
            module game;
            component Letter { uint code = 'A'; }
            prefab Glyph { Letter('×'); }
            const uint Space = ' ';
            singleton Game { uint n; }
            uint size(Characters s) { return s.count; }
            void Frame() { Count(); }
            void Count() { Game.n = size("") + Space + '0' + '\n' + '\'' + '\x41' + '…'; }
            """)], []);
        Assert.That(result.Problems.Select(p => p.Message), Is.Empty);
        Assert.That(result.Ir!.Helpers.Select(h => h.Text), Has.Some.Contains("{ 0u, {"));
        Assert.That(result.Ir!.Helpers.Select(h => h.Text), Has.Some.Contains("= 8230u;"));
        Assert.That(result.Ir!.Helpers.Select(h => h.Text), Has.Some.Contains("const uint Space = 32"));
        Assert.That(result.Ir!.Doll1Systems.Single(s => s.Name.StartsWith("Count__")).BodyText, Does.Contain("39 ").And.Contain("65 "));
    }

    [TestCase("void A(Health h) { h.hp = 1; }", "A: h is only read, so what is written to it is lost: to write it, take 'ref Health h'")]
    [TestCase("void A(in Health h) { h.hp++; }", "take 'ref Health h'")]
    [TestCase("void A(Health h) { --h.hp; }", "take 'ref Health h'")]
    [TestCase("void A(Health h) { h.seen[h.hp + 1].x += 2u; }", "take 'ref Health h'")]
    [TestCase("void A(Health h) { heal(2, h); }", "take 'ref Health h'")]
    [TestCase("void A(Health h) { raise(h.hp); }", "take 'ref Health h'")]
    [TestCase("void A(Buff b) { b.left = 0.0; }", "take 'ref Buff b'")]
    [TestCase("void A(Hit h) { h.damage = 2; }", "change a copy, 'Hit mine = h;'")]
    public void AWriteToWhatIsOnlyReadIsRefused(string system, string problem) => Assert.That(Written(system), Has.Some.Contains(problem));

    [TestCase("void A(ref Health h) { h.hp = 1; heal(2, h); raise(h.hp); }")]
    [TestCase("void A(Health h) { Health mine = h; mine.hp = shown(h); heal(mine.hp, mine); if (h.hp == 2 && h.seen[1].x <= 3u) mine.hp++; }")]
    [TestCase("void A(ref Buff b) { b.left -= 1.0; }")]
    public void WhatIsTakenByRefIsWritten(string system) => Assert.That(Written(system), Is.Empty);

    private static string[] Written(string system) => [.. FrameProgramTests.Read($$"""
        module game;
        component Health { int hp; uint2 seen[4]; }
        relation Buff by key { uint key; float left; }
        event Hit { int damage; }
        void heal(int by, inout Health h, int most = 9) { h.hp = min(h.hp + by, most); }
        void raise(inout int n) { n++; }
        int shown(Health h) { return h.hp; }
        void Frame() { Send(); A(); }
        void Send() { cmd.Emit(Hit(1)); }
        {{system}}
        """).Problems.Select(p => p.Problem)];
}
