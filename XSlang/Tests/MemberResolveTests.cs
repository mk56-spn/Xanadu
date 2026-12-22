using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>What a member means through a pointer, an aliased type and a fetched component, as rename and usages follow it.</summary>
public sealed class MemberResolveTests
{
    private const string Text = """
        struct Other { float top; };
        component View { float top; }
        float A(View* v) { float top = 2; return v->top + top; }
        float B(Entity e) { return get<View>(e).top + at<View>(e)->top; }
        float C(in ui.Box box, float y) { return box.size.y + y; }
        """;

    [Test]
    public void EveryWayToAFieldMeansThatField()
    {
        Symbol? field = Names.Of([Text]).SymbolAt(0, 1, 23);
        Assert.That(field!.Uses.Select(use => use.Line), Is.EqualTo(new[] { 2, 3, 3 }));
    }

    [Test]
    public void AParameterOfAnotherModulesTypeIsDeclared()
    {
        Code code = Code.Of(Text.Split('\n'));
        Variable box = code.VariablesIn(0, Text.Length).Single(variable => variable.Name == "box");
        Assert.That(box.Type, Is.EqualTo("ui.Box"));
        Assert.That(box.Uses, Has.Count.EqualTo(1));
    }

    [Test]
    public void APointersTypeKeepsItsStar() =>
        Assert.That(Code.Of(Text.Split('\n')).VariablesIn(0, Text.Length).Single(variable => variable.Name == "v").Type, Is.EqualTo("View*"));
}
