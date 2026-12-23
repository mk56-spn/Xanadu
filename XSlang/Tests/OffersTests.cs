using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>What can be written at a place (<see cref="Names.SpotAt"/>), the place marked with a bar in a line put into a small program that uses two modules.</summary>
public sealed class OffersTests
{
    private const string Fields = """
        module test.fields;
        public component Radius { float value; uint layers; }
        public component Offset { float2 by; }
        public tag Loud;
        public prefab Ball { Radius; }
        public event Hit { Entity self; Entity other; float force; }
        public enum Mode { Still, Moving }
        public struct Row { float2 at; Mode mode; }
        public pool Buffer rows { type: Row, rows: 8 }
        public singleton State { Mode mode; Entity last; }
        public string Title = "hello";
        public Row rowAt(uint k) { Row r = {}; return r; }
        public Radius grown(float by) { return Radius(by, 1); }
        public void Step() { Grow(); }
        public void Grow(ref Radius r) { r.value += 1; }
        float hidden(float x) { return x; }
        """;

    private const string Opened = """
        module test.opened;
        component Glow { float amount; }
        """;

    private const string Code = """
        module test.code;
        using test.fields as fields;
        using test.opened;
        component Paint { float3 colour; }
        tag Mine;
        prefab Ring : fields.Ball { Paint; }
        singleton Held { Entity hand; float since; }
        singleton Ground : Ring { }
        const float Floor = 10;
        // TOP
        void Frame()
        {
            fields.Step();
            // LIST
        }
        float helper(float2 at, fields.Row given, Entity who)
        {
            float speed = 1;
            Entity one = Held.hand;
            // BODY
            float later = 2;
            return speed;
        }
        [Threads(8)] void Fill(uint thread, float amount) { }
        fields.Mode modeOf(Entity e) { return fields.Mode.Still; }
        """;

    private static Spot? At(string place, string line)
    {
        int column = line.IndexOf('|');
        string[] lines = Code.Split('\n');
        int at = Array.FindIndex(lines, l => l.Trim() == "// " + place);
        lines[at] = line.Remove(column, 1);
        return Names.Of([string.Join('\n', lines)], [ModuleOutline.Of(Fields), ModuleOutline.Of(Opened)]).SpotAt(at, column);
    }

    private static string[] Offered(string place, string line) => [.. At(place, line)!.Choices.Select(choice => choice.Written)];

    private static string[] Expected(string place, string line) => [.. At(place, line)!.Choices.Where(choice => choice.Expected).Select(choice => choice.Written)];

    [Test]
    public void AfterAnAliasAreTheModulesPublicNames()
    {
        string[] offered = Offered("BODY", "fields.|");
        Assert.That(offered, Is.SupersetOf(new[] { "Radius", "Row", "Mode", "State", "rowAt", "grown", "rows", "Title", "TitleLength" }));
        Assert.That(offered, Does.Not.Contain("hidden").And.Not.Contain("Paint"));
    }

    [TestCase("given.|", new[] { "at", "mode" }, TestName = "A parameter's fields")]
    [TestCase("fields.rowAt(1).|", new[] { "at", "mode" }, TestName = "What a call returns")]
    [TestCase("fields.rows.slot(0)[k].|", new[] { "at", "mode" }, TestName = "A pool's row")]
    [TestCase("fields.State.|", new[] { "mode", "last" }, TestName = "A singleton's fields")]
    [TestCase("get<fields.Radius>(who).|", new[] { "value", "layers" }, TestName = "The component a get gives")]
    [TestCase("Ground.Paint.|", new[] { "colour" }, TestName = "A part of a singleton made as a prefab")]
    [TestCase("fields.Mode.|", new[] { "Still", "Moving" }, TestName = "An enum's cases")]
    [TestCase("fields.Mode::|", new[] { "Still", "Moving" }, TestName = "An enum's cases after Slang's ::")]
    [TestCase("who.|", new[] { "id", "gen" }, TestName = "An entity's own")]
    [TestCase("float2 v = 0; v.|", new string[0], TestName = "A vector's are left to the caller")]
    public void AfterADotIsWhatTheValueHas(string line, string[] members) =>
        Assert.That(Offered("BODY", line), Is.EqualTo(members));

    [Test]
    public void AVectorAfterADotGivesItsType() => Assert.That(At("BODY", "given.at.|")!.Type, Is.EqualTo("float2"));

    [Test]
    public void ASingletonMadeAsAPrefabHasItsPartsAndTheirFields() =>
        Assert.That(Offered("BODY", "Ground.|"), Is.SupersetOf(new[] { "Paint", "colour", "Radius", "value" }));

    [Test]
    public void CommandsAreOfferedAfterCmd() =>
        Assert.That(Offered("BODY", "cmd.|"), Is.SupersetOf(new[] { "Spawn", "SpawnChild", "Add", "Remove", "Set", "Emit", "EmitAfter", "Delete" }));

    [TestCase("cmd.Spawn(|)", new[] { "Ring", "fields.Ball" }, TestName = "Spawn wants a prefab")]
    [TestCase("cmd.Spawn(Ring, |)", new[] { "Paint", "Mine", "Glow", "fields.Radius", "fields.Offset", "fields.Loud", "fields.grown" }, TestName = "Then components, tags and what returns one")]
    [TestCase("cmd.Remove(who, |)", new[] { "Paint", "Mine", "Glow", "fields.Radius", "fields.Offset", "fields.Loud" }, TestName = "Remove wants them by name")]
    [TestCase("cmd.Set(who, |)", new[] { "Mine", "fields.Loud" }, TestName = "Set wants a tag")]
    [TestCase("cmd.Emit(|)", new[] { "fields.Hit" }, TestName = "Emit wants an event")]
    [TestCase("if (has<|", new[] { "Paint", "Mine", "Ring", "Glow", "fields.Radius", "fields.Offset", "fields.Loud", "fields.Ball" }, TestName = "has wants a part or a prefab")]
    [TestCase("fields.State.mode = |;", new[] { "fields.Mode.Still", "fields.Mode.Moving", "modeOf" }, TestName = "An enum's field wants its cases")]
    [TestCase("if (given.mode == |)", new[] { "fields.Mode.Still", "fields.Mode.Moving", "modeOf" }, TestName = "So does what it is compared with")]
    [TestCase("return |;", new[] { "speed", "Floor", "helper", "time", "dt", "beat" }, TestName = "A result wants the function's type")]
    public void WhatFitsIsMarked(string line, string[] fits) =>
        Assert.That(Expected("BODY", line).Where(name => !name.StartsWith("DrawOrder", StringComparison.Ordinal)), Is.SupersetOf(fits));

    [Test]
    public void OnlyTheseKindsFitASpawn() =>
        Assert.That(Expected("BODY", "cmd.Spawn(|)"), Has.None.EqualTo("Paint").And.None.EqualTo("fields.Hit").And.None.EqualTo("speed"));

    [Test]
    public void AnEntityIsWantedWhereOneGoes()
    {
        Assert.That(Expected("BODY", "Held.hand = |;"), Is.SupersetOf(new[] { "who", "one", "ENTITY_NONE" }).And.Not.Contain("speed"));
        Assert.That(Expected("BODY", "Entity e = |;"), Does.Not.Contain("e"), "a variable isn't there in its own value");
    }

    [Test]
    public void LocalsAreSeenFromWhereTheyAreDeclared()
    {
        string[] offered = Offered("BODY", "float x = |;");
        Assert.That(offered, Is.SupersetOf(new[] { "at", "given", "who", "speed", "one", "Floor", "helper", "fields.rowAt" }));
        Assert.That(offered, Does.Not.Contain("later").And.Not.Contain("x"));
        Assert.That(Offered("BODY", "float a = 1, b = |;"), Does.Contain("a").And.Not.Contain("b"));
    }

    [Test]
    public void AListOffersSystemsAndCodeDoesNot()
    {
        Assert.That(Offered("LIST", "|"), Does.Contain("Fill").And.Contain("fields.Grow"));
        Assert.That(Offered("BODY", "|"), Does.Not.Contain("Fill").And.Not.Contain("fields.Grow"));
    }

    [Test]
    public void ASystemIsCalledWithWhatItsListPasses()
    {
        Offered fill = At("LIST", "|")!.Choices.First(choice => choice.Written == "Fill").What;
        Assert.That((fill.Runs, fill.Passes), Is.EqualTo((true, "(float amount)")), "the thread's number is its own");
        Assert.That(At("LIST", "|")!.Choices.First(choice => choice.Written == "fields.Grow").What.Passes, Is.EqualTo("()"));
    }

    [TestCase("prefab Big : |", Want.Prefab, TestName = "A prefab's base")]
    [TestCase("prefab Big { |", Want.Part, TestName = "A prefab's parts")]
    [TestCase("component Big { |", Want.Type, TestName = "A component's fields")]
    [TestCase("void Move(ref |)", Want.Part, TestName = "A parameter")]
    [TestCase("using |", Want.Module, TestName = "A module")]
    [TestCase("[|", Want.Attribute, TestName = "A setting")]
    [TestCase("[Blend(|)]", Want.Word, TestName = "A blend mode")]
    [TestCase("pool Surface far[1] { |", Want.Word, TestName = "A pool's setting")]
    [TestCase("pool Buffer far { type: |", Want.Type, TestName = "A pool's rows")]
    public void EachPlaceOfADeclarationTakesItsOwn(string line, Want wants) => Assert.That(At("TOP", line)!.Expected, Is.EqualTo(wants));

    [Test]
    public void AnArgumentsNameIsOfferedInAPrefabAndASpawnOnly()
    {
        string[] Names(string place, string line) => [.. At(place, line)!.Choices.Where(c => c.What.Kind == OfferKind.Argument).Select(c => c.What.Name)];
        Assert.That(Names("TOP", "prefab Big { fields.Radius(|); }"), Is.EqualTo(new[] { "value", "layers" }));
        Assert.That(Names("BODY", "cmd.Spawn(Ring, fields.Radius(value: 2, |));"), Is.EqualTo(new[] { "layers" }));
        Assert.That(Names("BODY", "fields.Radius r = fields.Radius(|);"), Is.Empty, "ordinary code gives them in order");
    }

    [TestCase("// comm|", TestName = "In a comment")]
    [TestCase("float x = 1.|", TestName = "In a number")]
    [TestCase("uint x = 12|", TestName = "At a number's end")]
    public void NothingIsOfferedWhereNoNameGoes(string line) => Assert.That(At("BODY", line), Is.Null);

    [TestCase("float |", TestName = "A variable's name")]
    [TestCase("Entity ne|", TestName = "While it is typed")]
    public void NothingFitsWhereSomethingIsNamed(string line) => Assert.That(At("BODY", line)!.Choices, Is.Empty);

    [Test]
    public void ANameTypedAfterACommentIsStillOffered() =>
        Assert.That(Offered("BODY", "float x = /* the */ sp|;"), Does.Contain("speed"));

    [Test]
    public void EveryOverloadIsDescribed()
    {
        const string code = "float f(float a) { return a; } float f(float a, float b) { return f(a); }";
        Assert.That(Names.Of([code]).OfferedAt(0, code.LastIndexOf("f(", StringComparison.Ordinal)).Select(one => one.Takes), Is.EqualTo(new[] { "(float a)", "(float a, float b)" }));
    }
}
