using Friflo.Engine.ECS;
using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>The analysis as an ECS: what each layer leaves on the entities.</summary>
public sealed class AnalysisTests
{
    private static Analysis Of(string text) => Analysis.Of([("t.xs", text)]);

    private static Entity Item(Analysis analysis, string name) => analysis.Store.ComponentIndex<Named, string>()[name][0];

    [Test]
    public void EveryProblemIsFoundNotOnlyTheFirst()
    {
        Analysis analysis = Of("""
            image float4 shown;
            image float4 shown;
            system a each pixel px in shown reads nothing { }
            system b each pixel px in shown reads alsoNothing { }
            """);

        Assert.That(analysis.Problems.Select(problem => problem.Problem), Is.EqualTo(new[]
        {
            "shown is declared twice",
            "a reads or writes nothing, which isn't a list, image, resource, block or query of the stack",
            "b reads or writes alsoNothing, which isn't a list, image, resource, block or query of the stack",
        }));
    }

    [Test]
    public void AttributesAreReadWhateverTheyAreAndLintedAfter()
    {
        Analysis analysis = Of("""
            [Precise] [Compact] image float4 both;
            [Scale(0.5)] list float a[4];
            [Shared] outbox uint out;
            """);

        Assert.That(analysis.Program.Files[0].Items, Has.Count.EqualTo(3));
        Assert.That(analysis.Problems.Select(problem => (problem.Line, problem.Problem)), Is.EqualTo(new[]
        {
            (2, "a list takes [Kept], [Shared], [Host], [Cached], [History]; not [Scale]"),
            (1, "an image is [Precise] or [Compact], not both"),
            (3, "a [Shared] outbox is the frame's, so its size is written: [Shared] outbox uint out[n];"),
        }));
    }

    [Test]
    public void AnItemThatCantBeReadIsAProblemAndTheRestIsStillRead()
    {
        Analysis analysis = Of("""
            image float4 ;
            list uint keys[4];
            float4 look() { return 1; }
            """);

        Assert.That(analysis.Problems.Single().Line, Is.EqualTo(1));
        Assert.That(analysis.Program.Items.OfType<ListItem>().Single().Name, Is.EqualTo("keys"));
        Assert.That(Item(analysis, "look").Tags.Has<Kind.Slang>());
    }

    [Test]
    public void AnUnclosedStringIsAProblemAndTheFileIsStillCut()
    {
        Analysis analysis = Of("float4 look() { return \"oops; }\nlist uint keys[4];");

        Assert.That(analysis.Problems.First().Problem, Is.EqualTo("this string is never closed"));
        Assert.That(analysis.Program.Items.OfType<ListItem>().Single().Name, Is.EqualTo("keys"));
    }

    [Test]
    public void AWordMeansTheItemItNames()
    {
        Analysis analysis = Of("""
            image float4 shown;
            float4 look(float2 uv) { return 1; }
            system paint each pixel px in shown { px.value = look(px.uv); }
            """);
        Entity look = Item(analysis, "look");

        Entity[] uses = [.. look.GetIncomingLinks<Means>().Select(link => link.Entity)];
        Assert.That(uses.Select(word => word.GetComponent<Lexeme>().Token.Line), Is.EqualTo(new[] { 3 }));
        Assert.That(look.GetComponent<Declares>().Name.GetComponent<Lexeme>().Token.Line, Is.EqualTo(2));
        Assert.That(Item(analysis, "paint").Tags.Has<Kind.System>());
    }

    [Test]
    public void AFieldMeansNothing()
    {
        Analysis analysis = Of("""
            image float4 shown;
            image float4 uv;
            system paint each pixel px in shown reads uv { px.value = px.uv.x; }
            """);

        Assert.That(Item(analysis, "uv").GetIncomingLinks<Means>().Count, Is.EqualTo(1));   // reads uv, not px.uv
    }
}
