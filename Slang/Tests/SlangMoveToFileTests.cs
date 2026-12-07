using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class SlangMoveToFileTests
{
    [Test]
    public void MovesFunctionWithLeadingDocCommentAndKeepsFolder()
    {
        string[] lines =
        [
            "/// Helper.",
            "float helper(float x) { return x * 2; }",
            "",
            "/// Fragment look.",
            "float4 boxLook(ItemInput i)",
            "{",
            "    return float4(helper(i.uv.x), 0, 0, 1);",
            "}",
        ];

        (MoveToFilePlan? plan, string? refused) = SlangMoveToFile.For(lines, 5, "ui/materials.xs", ["ui/materials.xs"]);
        Assert.That(refused, Is.Null);
        Assert.That(plan, Is.Not.Null);
        Assert.That(plan!.Name, Is.EqualTo("boxLook"));
        Assert.That(plan.FileName, Is.EqualTo("ui/boxLook.xs"));
        Assert.That(plan.Content, Is.EqualTo("/// Fragment look.\nfloat4 boxLook(ItemInput i)\n{\n    return float4(helper(i.uv.x), 0, 0, 1);\n}\n"));
        Assert.That(Apply(lines, plan.Removal), Is.EqualTo("/// Helper.\nfloat helper(float x) { return x * 2; }"));
    }

    [Test]
    public void MovesMiddleSystemAndCollapsesGap()
    {
        string[] lines =
        [
            "image float4 shown;",
            "",
            "system draw each i < 4",
            "{",
            "    raster quad each fragment ItemInput f { merge 1 into frame; }",
            "}",
            "",
            "float4 shade(ItemInput i) { return 1; }",
        ];

        (MoveToFilePlan? plan, string? refused) = SlangMoveToFile.For(lines, 3, "main.xs", ["main.xs", "draw.xs"]);
        Assert.That(refused, Is.Null);
        Assert.That(plan!.FileName, Is.EqualTo("draw2.xs"));
        Assert.That(Apply(lines, plan.Removal), Is.EqualTo("image float4 shown;\n\nfloat4 shade(ItemInput i) { return 1; }"));
    }

    [Test]
    public void RefusesOnlyDeclarationOrGlobal()
    {
        string[] alone = ["float4 shade(ItemInput i) { return 1; }"];
        Assert.That(SlangMoveToFile.For(alone, 0, "shade.xs", ["shade.xs"]).Plan, Is.Null);

        string[] withGlobal = ["image float4 shown;", "float4 shade(ItemInput i) { return 1; }"];
        Assert.That(SlangMoveToFile.For(withGlobal, 0, "shade.xs", ["shade.xs"]).Plan, Is.Null);
    }

    private static string Apply(string[] lines, SlangEdit edit)
    {
        int endLine = edit.EndLine >= 0 ? edit.EndLine : edit.Line;
        string joined = string.Join('\n', lines);
        int start = Offset(lines, edit.Line, edit.From);
        int end = Offset(lines, endLine, edit.To);
        return joined[..start] + edit.Text + joined[end..];
    }

    private static int Offset(string[] lines, int line, int column)
    {
        int at = 0;
        for (int i = 0; i < line; i++)
            at += lines[i].Length + 1;
        return at + column;
    }
}
