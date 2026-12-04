using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Xanadu.Serialisation.Shaders;
using Xanadu.Slang;

namespace Xanadu.Tests.Shaders;

/// <summary>The live templates file: templates read whole, what can't be read said by line, and the shipped file clean.</summary>
[TestFixture]
public sealed class CodeTemplateTextTests
{
    private static (System.Collections.Generic.List<CodeTemplate> Templates, System.Collections.Generic.List<string> Problems) Read(string text) =>
        CodeTemplateText.Read(Encoding.UTF8.GetBytes(text));

    [Test]
    public void ATemplateHasItsNameScopeHeaderDocAndBody()
    {
        (var templates, var problems) = Read("""
            # a comment
            @template for body
            header: for (int i = 0; i < n; i++)
            doc: Loops.
            doc: Twice.
            ---
            for (int $i$ = 0; $i$ < $n$; $i$++)
            {
                $END$
            }


            @template uniform top
            ---
            [Default(1)] uniform float $name$;
            """);

        Assert.That(problems, Is.Empty);
        Assert.That(templates, Has.Count.EqualTo(2));
        Assert.That(templates[0], Is.EqualTo(new CodeTemplate("for", TemplateScope.Body, "for (int i = 0; i < n; i++)",
            "for (int $i$ = 0; $i$ < $n$; $i$++)\n{\n    $END$\n}", "Loops.\nTwice.")));
        // Without a header, the body's first line is how it shows.
        Assert.That(templates[1].Header, Is.EqualTo("[Default(1)] uniform float $name$;"));
        Assert.That(templates[1].Scope, Is.EqualTo(TemplateScope.Top));
    }

    [Test]
    public void ABodyMayHoldLinesThatLookLikeKeys()
    {
        (var templates, _) = Read("@template note top\n---\n# not a comment here\nheader: kept\n");
        Assert.That(templates.Single().Body, Is.EqualTo("# not a comment here\nheader: kept"));
    }

    [Test]
    public void WhatCantBeReadIsLeftOutAndSaidByLine()
    {
        (var templates, var problems) = Read("""
            @template bad nowhere
            ---
            x
            @template empty body
            ---
            @template 9lives body
            ---
            y
            stray line
            @template good body
            ---
            z
            """);

        Assert.That(templates.Select(t => t.Name), Is.EqualTo(new[] { "good" }));
        Assert.That(problems, Has.Count.EqualTo(3));
        Assert.That(problems[0], Does.StartWith("line 1:"));
        Assert.That(problems[1], Does.StartWith("line 4:"));
        Assert.That(problems[2], Does.StartWith("line 6:"));
    }

    [Test]
    public void TheShippedFileReadsCleanlyWithTheSnippetsItStartedWith()
    {
        (var templates, var problems) = CodeTemplateText.Read(File.ReadAllBytes(RepoFile("Assets/Shaders/templates.txt")));

        Assert.That(problems, Is.Empty);
        Assert.That(templates.Select(t => t.Name), Is.SupersetOf(new[] { "shade", "graph", "deform", "if", "for", "uniform" }));
        Assert.That(templates.Where(t => t.Scope == TemplateScope.Entry).Select(t => t.Name), Is.EquivalentTo(new[] { "shade", "graph", "deform" }));
    }

    private static string RepoFile(string relative)
    {
        for (string? dir = System.AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            string candidate = Path.Combine(dir, relative);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException(relative);
    }
}
