namespace Xanadu.Slang.Tests;

/// <summary>The live templates the completion tests offer.</summary>
internal static class TestTemplates
{
    /// <summary>Live templates as Assets/Shaders/templates.txt ships some (the file itself is read in Xanadu.Tests).</summary>
    public static readonly CodeTemplate[] All =
    [
        new("shade", TemplateScope.Entry, "float4 shade(Canvas canvas)", "float4 shade(Canvas canvas)\n{\n    $END$\n}", "The pixel colour."),
        new("deform", TemplateScope.Entry, "ItemVertex deform(ItemVertex v)", "ItemVertex deform(ItemVertex v)\n{\n    $END$\n    return v;\n}"),
        new("if", TemplateScope.Body, "if (condition)", "if ($condition$)\n{\n    $END$\n}"),
        new("for", TemplateScope.Body, "for (int i = 0; i < n; i++)", "for (int $i$ = 0; $i$ < $count=n$; $i$++)\n{\n    $END$\n}"),
        new("uniform", TemplateScope.Top, "[Default(1)] uniform float name;", "[Default(1)] uniform float $name$;"),
        new("uniform", TemplateScope.Top, "[Default(colours.white)] uniform colour name;", "[Default(colours.white)] uniform colour $name$;"),
    ];
}
