using System.Linq;
using NUnit.Framework;
using XSlang;

namespace Xanadu.Slang.Tests;

/// <summary>The completion list of a frame list: what is listed for the letters typed, what each entry writes in, and when it opens by itself.</summary>
public sealed class FrameCompletionsTests
{
    private const string Code = """
        component Paint { float3 colour; float gloss; }
        component Speed { float value; }
        tag Loud;
        prefab Ring { Paint; }
        enum Mode { Still, Moving }
        singleton Held { Entity hand; Mode mode; }
        // TOP
        void Move(ref Speed s) { s.value += 1; }
        void Start() { cmd.Spawn(Ring); }
        void Frame()
        {
            Move();
            // LIST
        }
        float helper(float2 at, Entity who)
        {
            float speed = 1;
            // BODY
            return speed;
        }
        """;

    private static (FrameCompletions? Read, string Line, int Number, int Column) At(string place, string line)
    {
        int column = line.IndexOf('|');
        string[] lines = Code.Split('\n');
        int number = System.Array.FindIndex(lines, l => l.Trim() == "// " + place);
        lines[number] = line = line.Remove(column, 1);
        return (FrameCompletions.Read(Names.Of([string.Join('\n', lines)]), line, number, column, ""), line, number, column);
    }

    private static Completion[] Listed(string place, string line, bool all = false)
    {
        (FrameCompletions? read, string text, _, int column) = At(place, line);
        return [.. read!.At(text[read.Start..column], all) ?? []];
    }

    [TestCase("BODY", "hel|", "helper($END$)", TestName = "A function's brackets, the caret between them")]
    [TestCase("BODY", "hel|(at, who);", "helper", TestName = "None where they are already")]
    [TestCase("LIST", "Mo|", "Move();$END$", TestName = "A system in a list is a whole statement")]
    [TestCase("LIST", "Mo|;", "Move()$END$", TestName = "The semicolon there already is kept")]
    [TestCase("BODY", "cmd.Spawn(Ring, Pa|)", "Paint($END$)", TestName = "A component made has its fields in brackets")]
    [TestCase("BODY", "cmd.Remove(who, Pa|)", "Paint", TestName = "One named has none")]
    [TestCase("BODY", "cmd.Spawn(Ring, Lo|)", "Loud", TestName = "Nor has a tag")]
    [TestCase("BODY", "if (has|)", "has<$Part$>($END$)", TestName = "What takes a type gets a field for it")]
    [TestCase("TOP", "prefab Big { Paint(gl|); }", "gloss: ", TestName = "An argument's name with its colon")]
    [TestCase("BODY", "float x = smoo|;", "smoothstep($END$)", TestName = "Slang's own functions")]
    public void WhatAnEntryWritesIn(string place, string line, string text) => Assert.That(Listed(place, line)[0].Text, Is.EqualTo(text));

    [TestCase("cmd.Spawn(|)", "Ring", TestName = "A prefab to spawn")]
    [TestCase("Held.hand = |;", "who", TestName = "An entity, the nearest first")]
    [TestCase("Held.mode = |;", "Mode.Moving", TestName = "An enum's cases")]
    [TestCase("float2 v = 0; v.|", "x", TestName = "A vector's components in their order")]
    public void ItOpensByItselfWhereOneKindOfThingGoes(string line, string first) => Assert.That(Listed("BODY", line)[0].Name, Is.EqualTo(first));

    [TestCase("|", TestName = "Not on an empty line")]
    [TestCase("float x = |;", TestName = "Not for a number")]
    [TestCase("cmd.Spawn(Ring,|", TestName = "Not right after a comma, where a line may end")]
    public void ItStaysShutElsewhereUntilAsked(string line)
    {
        Assert.That(Listed("BODY", line), Is.Empty);
        Assert.That(Listed("BODY", line, all: true), Is.Not.Empty);
    }

    [Test]
    public void ItClosesOnceTheWordIsWhole() => Assert.That(Listed("BODY", "float x = speed|;"), Is.Empty, "Enter is a new line again");

    [Test]
    public void ItHoldsWhileTheSameWordIsTyped()
    {
        (FrameCompletions? read, string line, int number, int column) = At("BODY", "float x = he|;");
        Assert.That(read!.Holds(line, number, column), Is.True);
        Assert.That(read.Holds("float x = help;", number, column + 2), Is.True, "more letters");
        Assert.That(read.Holds("float x = ;", number, column - 2), Is.True, "none left");
        Assert.That(read.Holds("float x = he.;", number, column + 1), Is.False, "a dot is another place");
        Assert.That(read.Holds("float y = he;", number, column), Is.False, "the line changed before it");
        Assert.That(read.Holds(line, number + 1, column), Is.False);
    }

    [Test]
    public void AFieldsTypeListsTheNumberTypesFirst() =>
        Assert.That(Listed("TOP", "component Big { fl|").Take(4).Select(entry => entry.Name), Is.EqualTo(new[] { "float", "float2", "float2x2", "float3" }));

    [TestCase("pool |", "Buffer", TestName = "A pool's kind")]
    [TestCase("pool Surface far[1] { fo|", "format", TestName = "A pool's setting")]
    [TestCase("pool Surface far[1] { life: |", "multi_frame", TestName = "What it can be")]
    [TestCase("[Thr|", "Threads", TestName = "A system's setting")]
    public void DeclarationsListTheirOwnWords(string line, string first) => Assert.That(Listed("TOP", line)[0].Name, Is.EqualTo(first));

    [TestCase("cmd.Spawn(Ring)", "Spawn", "(Prefab prefab, Part parts…) → Entity", TestName = "A command")]
    [TestCase("cmd.Spawn(Ring, Paint(1))", "Paint", "(float3 colour, float gloss)", TestName = "A component's fields")]
    [TestCase("float x = lerp(0, 1, 2);", "lerp", "(a, b, t) → a's type", TestName = "Slang's own")]
    [TestCase("float x = time;", "time", "float", TestName = "The engine's values")]
    public void ANameIsDescribed(string line, string name, string detail)
    {
        string[] lines = Code.Split('\n');
        int number = System.Array.FindIndex(lines, l => l.Trim() == "// BODY");
        lines[number] = line;
        Assert.That(FrameCompletions.DescribeAt(Names.Of([string.Join('\n', lines)]), line, number, line.IndexOf(name, System.StringComparison.Ordinal))[0].Detail, Is.EqualTo(detail));
    }
}
