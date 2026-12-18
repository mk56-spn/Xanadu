using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Author code in the Slang a Spine program lowers to, marked with where it came from: a <c>#line</c> naming its
/// <c>.xs</c> file and line before it, and <c>#line default</c> after, so Slang's problems in a system or a helper
/// land on the module's own line (Docs/xslang/spine.md §12.6) and the generated code around it keeps its own.
/// </summary>
internal static class SpineLines
{
    /// <summary><paramref name="code"/>, whose first line is line <paramref name="line"/> of <paramref name="label"/>; unmarked when the line isn't known (0).</summary>
    public static string Mark(string label, int line, string code) =>
        line <= 0 ? code : $"#line {line} \"{label.Replace("\\", "/").Replace("\"", "'")}\"\n{code}\n#line default";

    /// <summary>The source line of a token in a body whose first line is <paramref name="startLine"/>; 0 when unknown.</summary>
    public static int At(XsToken token, int startLine) => startLine <= 0 ? token.Line : startLine + token.Line - 1;
}
