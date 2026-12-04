using System.Linq;
using NUnit.Framework;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Tests;

/// <summary>A template body's fields: written as their names or given text, linked by name, $END$ the final caret, $$ a dollar.</summary>
[TestFixture]
public sealed class TextTemplateTests
{
    [Test]
    public void FieldsAreWrittenAsTheirNamesAndFoundWhereTheyLand()
    {
        TextTemplate template = TextTemplate.Expand("if ($condition$)\n{\n    $END$\n}");

        Assert.That(template.Text, Is.EqualTo("if (condition)\n{\n    \n}"));
        Assert.That(template.Fields, Is.EqualTo(new[] { new TemplateField("condition", 4, 9) }));
        Assert.That(template.End, Is.EqualTo(template.Text.IndexOf("    \n", System.StringComparison.Ordinal) + 4));
    }

    [Test]
    public void AGivenTextStartsTheFieldAndEveryPlaceOfItsNameTakesIt()
    {
        TextTemplate template = TextTemplate.Expand("for (int $i$ = 0; $i$ < $count=n$; $i$++)");

        Assert.That(template.Text, Is.EqualTo("for (int i = 0; i < n; i++)"));
        Assert.That(template.Names, Is.EqualTo(new[] { "i", "count" }));
        Assert.That(template.Fields.Where(f => f.Name == "i").Select(f => f.Start), Is.EqualTo(new[] { 9, 16, 23 }));
        Assert.That(template.Fields.Single(f => f.Name == "count"), Is.EqualTo(new TemplateField("count", 20, 1)));
    }

    [Test]
    public void LaterPlacesOfANameTakeTheTextGivenFirst()
    {
        TextTemplate template = TextTemplate.Expand("$x=one$ $x$");
        Assert.That(template.Text, Is.EqualTo("one one"));
    }

    [Test]
    public void WithoutEndTheCaretEndsAfterTheBody()
    {
        TextTemplate template = TextTemplate.Expand("uniform float $name$;");
        Assert.That(template.End, Is.EqualTo(template.Text.Length));
    }

    [Test]
    public void DoubleDollarsAndStrayDollarsStayText()
    {
        TextTemplate template = TextTemplate.Expand("a $$b$ c $ d $not a field");
        Assert.That(template.Text, Is.EqualTo("a $b$ c $ d $not a field"));
        Assert.That(template.Fields, Is.Empty);
    }

    [Test]
    public void LinesAfterTheFirstTakeTheIndentAndFieldsMoveWithIt()
    {
        TextTemplate template = TextTemplate.Expand("if ($c$)\n{\n    $END$\n}", "    ");

        Assert.That(template.Text, Is.EqualTo("if (c)\n    {\n        \n    }"));
        Assert.That(template.Place(template.End, 3, 4), Is.EqualTo((5, 8)));
        Assert.That(template.Place(template.Fields[0].Start, 3, 4), Is.EqualTo((3, 8)));
    }
}
