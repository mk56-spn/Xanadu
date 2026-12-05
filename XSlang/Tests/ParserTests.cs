using System.Linq;
using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>The front end: tokens, each declaration and domain, the statements found in bodies (grammar.md §1–§5).</summary>
public sealed class ParserTests
{
    private static XsFile Parse(string text) => Parser.ParseFile("t.xs", text);

    [Test]
    public void TokensKeepTheirLines()
    {
        List<Token> tokens = Lexer.Read("a // one\n/* two\n */ 1.5e-3f \"s\" += #x", "t");
        Assert.That(tokens.Select(token => token.Text), Is.EqualTo(new[] { "a", "1.5e-3f", "\"s\"", "+=", "#", "x" }));
        Assert.That(tokens[1].Line, Is.EqualTo(3));
    }

    [Test]
    public void ADirectiveIsOneToken()
    {
        List<Token> tokens = Lexer.Read("#line 4 \"x\"\nfloat a;", "t");
        Assert.That(tokens[0].Kind, Is.EqualTo(TokenKind.Directive));
        Assert.That(tokens[1].Line, Is.EqualTo(2));
    }

    [Test]
    public void PlainSlangPassesThroughWithItsName()
    {
        XsFile file = Parse("""
            import xanadu;
            static const float3 AT[2] = { float3(0), float3(1) };
            float3 padAt(int k) => AT[k];
            struct Drawn : IPicture { float2 pixels; };
            float4 shade(ItemInput i) { return 1; }
            """);
        Assert.That(file.Items, Has.All.TypeOf<SlangItem>());
        Assert.That(file.Items.Cast<SlangItem>().Select(item => item.Name), Is.EqualTo(new[] { null, null, "padAt", "Drawn", "shade" }));
    }

    [Test]
    public void SharedAndViewDeclarationsParse()
    {
        XsFile file = Parse("""
            image float heat shared;
            list float4 spots[8] shared;
            resource uint hits shared;
            image float4 mirrored view;
            outbox uint seen[4];
            """);
        Assert.That(((ImageItem)file.Items[0]).Life, Is.EqualTo(ImageLife.Shared));
        Assert.That(((ListItem)file.Items[1]).Shared);
        Assert.That(((ResourceItem)file.Items[2]).Shared);
        Assert.That(((ImageItem)file.Items[3]).View);
        Assert.That(((OutboxItem)file.Items[4]).Size, Is.EqualTo("4"));
        Assert.That(((OutboxItem)Parse("outbox Game game;").Items[0]).Size, Is.Null);
        Assert.That(((ListItem)Parse("list Particle particles[CAP] host;").Items[0]).Host);
        Assert.That(((ListItem)Parse("list float4 points[N] cached;").Items[0]).Cached);
        Assert.That(() => Parse("list float4 points[N] cached host;"), Throws.InstanceOf<XsError>());
        Assert.That(((ListItem)Parse("list float4 points[];").Items[0]).Size, Is.Null);
        Assert.That(() => Parse("list float4 points[] shared;"), Throws.InstanceOf<XsError>());
        BlockItem block = (BlockItem)Parse("block Gathered<Entity> living[CAP] cached;").Items[0];
        Assert.That((block.Type, block.Sizes.Single(), block.Cached), Is.EqualTo(("Gathered<Entity>", "CAP", true)));
        Assert.That(() => Parse("image float4 far view kept;"), Throws.InstanceOf<XsError>());

        XsFile sized = Parse("image float4 bloom scale 0.5;\nimage float4 held[MAX_W, MAX_H] kept;");
        Assert.That(((ImageItem)sized.Items[0]).Scale, Is.EqualTo("0.5"));
        Assert.That((((ImageItem)sized.Items[1]).Width, ((ImageItem)sized.Items[1]).Height), Is.EqualTo(("MAX_W", "MAX_H")));
        Assert.That(() => Parse("image float4 both[4, 4] scale 0.5;"), Throws.InstanceOf<XsError>());
        Assert.That(((ImageItem)Parse("image float far cached clear 130;").Items[0]).Clear, Is.EqualTo("130"));
        Assert.That(((ImageItem)Parse("image float4 mip scale 0.5 compact;").Items[0]).Texel, Is.EqualTo("compact"));
        Assert.That(() => Parse("image float4 both precise compact;"), Throws.InstanceOf<XsError>());
        Assert.That(() => Parse("image float4 seen view precise;"), Throws.InstanceOf<XsError>());
    }

    [Test]
    public void DeclarationsParse()
    {
        XsFile file = Parse("""
            list scene.Part parts[PARTS];
            image float4 far cached;
            image float4 before previous shown;
            resource Marble marble;
            component Spark { float2 position; float lived() { return 0; } }
            tag Dead;
            query living = entity with Spark max COUNT;
            present(shown);
            """);
        var list = (ListItem)file.Items[0];
        Assert.That((list.Type, list.Name, list.Size), Is.EqualTo(("scene.Part", "parts", "PARTS")));
        Assert.That(((ImageItem)file.Items[1]).Life, Is.EqualTo(ImageLife.Cached));
        Assert.That(((ImageItem)file.Items[2]).Previous, Is.EqualTo("shown"));
        Assert.That(((ResourceItem)file.Items[3]).Type, Is.EqualTo("Marble"));
        Assert.That(((ComponentItem)file.Items[4]).Name, Is.EqualTo("Spark"));
        Assert.That(((TagItem)file.Items[5]).Name, Is.EqualTo("Dead"));
        Assert.That(((QueryItem)file.Items[6]).Most, Is.EqualTo("COUNT"));
        Assert.That(((UseItem)file.Items[7]).Arguments, Is.EqualTo(new[] { "shown" }));
    }

    [Test]
    public void EveryDomainParses()
    {
        XsFile file = Parse("""
            system a once writes m { }
            system b in Sim each i < births.due max COUNT reads births { }
            system c in Sim after b each entity e (inout Spark s, in Other o) with T without U { }
            system d each row k (inout Dot d) in dots { }
            system f each pixel px in shown reads far { }
            system g each entity e (in Spark s) in living { }
            """);
        SystemItem[] systems = [.. file.Items.Cast<SystemItem>()];
        Assert.That(systems[0].Domain, Is.TypeOf<OnceDomain>());
        Assert.That(systems[0].Writes, Is.EqualTo(new[] { "m" }));
        var index = (IndexDomain)systems[1].Domain;
        Assert.That((index.Index, index.Count, index.Most), Is.EqualTo(("i", "births.due", "COUNT")));
        Assert.That(systems[1].Group, Is.EqualTo("Sim"));
        var entity = (EntityDomain)systems[2].Domain;
        Assert.That(entity.Columns.Select(column => (column.Access, column.Type, column.Name)),
            Is.EqualTo(new[] { (Access.InOut, "Spark", "s"), (Access.In, "Other", "o") }));
        Assert.That((entity.With, entity.Without, systems[2].After), Is.EqualTo((new[] { "T" }, new[] { "U" }, new[] { "b" })));
        Assert.That(((RowDomain)systems[3].Domain).List, Is.EqualTo("dots"));
        Assert.That(systems[4].Own, Is.EqualTo("shown"));
        Assert.That(((EntityDomain)systems[5].Domain).Query, Is.EqualTo("living"));
    }

    [Test]
    public void UniformsParseWithTheirAttributesAndValue()
    {
        XsFile file = Parse("""
            uniform float speed = 0.5;
            [Options("a|b")] [Fit] uniform float2 box = float2(1, 2);
            uniform colour tint;
            """);
        UniformItem[] uniforms = [.. file.Items.Cast<UniformItem>()];
        Assert.That(uniforms.Select(u => (u.Attributes, u.Type, u.Name, u.Default)), Is.EqualTo(new[]
        {
            ("", "float", "speed", (string?)"0.5"),
            ("[Options(\"a|b\")] [Fit]", "float2", "box", "float2(1, 2)"),
            ("", "colour", "tint", null),
        }));
    }

    [Test]
    public void MeshletsParseWithTheirLaunch()
    {
        XsFile file = Parse("""
            system a each meshlet m (3 corners, 1 triangle) { raster m }
            system b launch grid(8, W) cell c count starsIn(c) each meshlet m (mesh.Star<6>) { raster m }
            """);
        SystemItem[] systems = [.. file.Items.Cast<SystemItem>()];
        var counted = (MeshletDomain)systems[0].Domain;
        Assert.That((counted.Part, counted.Corners, counted.Triangles, counted.Shape), Is.EqualTo(("m", "3", "1", (string?)null)));
        Assert.That(systems[0].Launch, Is.Null);
        Assert.That(((MeshletDomain)systems[1].Domain).Shape, Is.EqualTo("mesh.Star<6>"));
        Assert.That(systems[1].Launch, Is.EqualTo(new Launch("8", "W", "c", "starsIn(c)")));
        Assert.That(systems[1].Statements.Single().At.Of(file.Text), Is.EqualTo("raster m"));
    }

    [Test]
    public void BodiesHoldTheirStatements()
    {
        XsFile file = Parse("""
            system b each i < 4
            {
                Entity e = spawn;
                if (e is none) return;
                add s to e;
                despawn e;
                raster 4 corners of corner as strip
                each fragment ItemInput i { merge look(i) into frame with blend add; }
                list.add(1);
            }
            """);
        var system = (SystemItem)file.Items[0];
        Assert.That(system.Statements.Select(statement => statement.Kind).ToArray(), Is.EqualTo(new[]
        {
            StatementKind.Spawn, StatementKind.IsNone, StatementKind.Add, StatementKind.Despawn,
            StatementKind.Raster, StatementKind.Fragment, StatementKind.Merge,
        }));
        Assert.That(system.Draws);
        Assert.That(system.Statements[4].At.Of(file.Text), Is.EqualTo("raster 4 corners of corner as strip"));
    }

    [Test]
    public void ProblemsNameTheirLine()
    {
        var error = Assert.Throws<XsError>(() => Parse("list float a[4];\nimage float4 b cached kept;"));
        Assert.That(error!.Message, Does.StartWith("t.xs(2): error: "));
    }
}
