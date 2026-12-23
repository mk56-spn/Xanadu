using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The shader library precompiled to <c>.slang-module</c> files, so a compile
/// loads the library ready-checked instead of parsing and checking every module
/// again: most of a fresh compile's time went there. A library and set of defines
/// has a folder in the shader cache, put first on the include path, where each module
/// is built when a compile first imports it (<see cref="SlangModuleFolder"/>); Slang
/// takes a <c>.slang-module</c> over the source beside it.
/// <para>
/// Each built module is also kept in a store by what it was built from (its text, what it
/// imports, and the defines when its text reads one), and a build takes from there what it
/// can. So an edit builds only the edited module and those that import it, and another set
/// of defines (the chart's binding moves with an effect's textures) only <c>xanadu.stage</c>,
/// which reads them: the modules that import it are the same bytes either way.
/// </para>
/// </summary>
/// <remarks>
/// Slang never asks whether a module is stale, so the folder is named by a hash of
/// every library file (and the defines baked into <c>xanadu.stage</c>): any edit
/// builds a fresh set. Anything that fails leaves the caller on the plain source.
/// <para>
/// Slang (2026.21–22) can't read back a stored vector or matrix made from several
/// numbers (<c>static const float4 gold = float4(1, 0.84, 0, 1)</c>): an importer
/// that uses one dies with "Generic type/value shouldn't be handled here!". So the
/// copy built from has each such constant as a getter, on the same line so
/// diagnostics keep their places; the library itself stays as written. A mutable
/// global made that way still fails, so the library doesn't declare any.
/// </para>
/// </remarks>
public static partial class SlangModules
{
    [GeneratedRegex(@"(public\s+)?static\s+const\s+((?:colour|(?:float|int|uint|half|bool|double)[234](?:x[234])?))\s+([^;]+);")]
    private static partial Regex VectorConstant();

    [GeneratedRegex(@"^\s*(?:__exported\s+)?import\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex Import();

    /// <summary>A stored vector constant as a getter, in the same place on the same lines.</summary>
    public static string AsGetters(string source) => AsGetters(source, requirePublic: true);

    /// <summary>Rewrites vector/matrix <c>static const</c> declarations (including comma-separated lists) into <c>property</c> getters. Those in a type or a function stay as written: a function can't hold a property, and a type's can't be static.</summary>
    internal static string AsGetters(string source, bool requirePublic)
    {
        var scopes = new Scopes(source);
        return VectorConstant().Replace(source, match =>
        {
            bool isPublic = match.Groups[1].Success;
            if ((requirePublic && !isPublic) || !scopes.InModule(match.Index))
                return match.Value;
            string prefix = isPublic ? "public " : "";
            string type = match.Groups[2].Value;
            string decls = match.Groups[3].Value;
            List<string> parts = SplitTopLevel(decls);
            var sb = new System.Text.StringBuilder(match.Length + 32);
            foreach (string part in parts)
            {
                int eq = part.IndexOf('=');
                // An array stays as written: a property can't be one.
                if (eq < 0 || part.AsSpan(0, eq).Contains('['))
                    return match.Value;
                string name = part[..eq].Trim();
                string value = part[(eq + 1)..];
                if (sb.Length > 0)
                    sb.Append(' ');
                sb.Append($"{prefix}property {type} {name} {{ get {{ return {value.Trim()}; }} }}");
                // Keep any newlines from the initializer so diagnostics keep their line numbers.
                int nl = part.Count(c => c == '\n');
                for (int n = 0; n < nl; n++)
                    sb.Append('\n');
            }
            return sb.ToString();
        });
    }

    [GeneratedRegex(@"\bnamespace\b")]
    private static partial Regex NamespaceHead();

    /// <summary>
    /// Reads a source's braces from start to end, telling the module's own scope, and its namespaces', from the inside of a
    /// type or function by what comes before each brace, outside parentheses.
    /// </summary>
    private sealed class Scopes(string text)
    {
        private int _inside;
        private readonly System.Text.StringBuilder _head = new();
        private int _at, _parens;

        /// <summary>Whether no brace but a namespace's is open at <paramref name="index"/>; ask in rising order.</summary>
        public bool InModule(int index)
        {
            while (_at < index)
                Step();
            return _inside == 0;
        }

        private void Step()
        {
            char c = text[_at];
            if (c == '/' && _at + 1 < text.Length && text[_at + 1] is ('/' or '*'))
            {
                bool line = text[_at + 1] == '/';
                int end = text.IndexOf(line ? "\n" : "*/", _at + 2, StringComparison.Ordinal);
                _at = end < 0 ? text.Length : end + (line ? 1 : 2);
                _head.Append(' ');
                return;
            }
            _at++;
            switch (c)
            {
                case '"' or '\'':
                    // One left open (an apostrophe in an #error) ends with its line.
                    while (_at < text.Length && text[_at] != c && text[_at] != '\n')
                        _at += text[_at] == '\\' ? 2 : 1;
                    _at = Math.Min(_at + 1, text.Length);
                    break;
                case '(':
                    _parens++;
                    break;
                case ')':
                    _parens = Math.Max(0, _parens - 1);
                    break;
                case '{':
                    if (_inside > 0 || !NamespaceHead().IsMatch(_head.ToString()))
                        _inside++;
                    Reset();
                    break;
                case '}':
                    _inside = Math.Max(0, _inside - 1);
                    Reset();
                    break;
                case ';' when _parens == 0:
                    Reset();
                    break;
                default:
                    if (_parens == 0)
                        _head.Append(c);
                    break;
            }
        }

        private void Reset()
        {
            _head.Clear();
            _parens = 0;
        }
    }

    private static List<string> SplitTopLevel(string text)
    {
        List<string> parts = [];
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth = Math.Max(0, depth - 1);
            else if (c == ',' && depth == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }

    /// <summary>
    /// A global's declaration: <c>[Global] public StructuredBuffer&lt;T&gt; name;</c>.
    /// Its binding is the API's to give.
    /// </summary>
    [GeneratedRegex(@"\[Global\](\s*public\s+StructuredBuffer\s*<[^>]+>\s+(\w+)\s*;)")]
    public static partial Regex GlobalDeclaration();

    /// <summary>The define holding where global <paramref name="name"/> binds, for the stage being compiled.</summary>
    public static string GlobalBindingDefine(string name) => "XANADU_GLOBAL_" + name;

    /// <summary>The define holding the descriptor set the globals bind in.</summary>
    public const string GlobalSetDefine = "XANADU_GLOBAL_SET";

    /// <summary>Each <c>[Global]</c> marker as its canonical binding in set 0 (<see cref="SpirvBindings.GlobalBase"/>), on the same line.</summary>
    public static string WithGlobalBindings(string source, IReadOnlyDictionary<string, int> globals) =>
        GlobalDeclaration().Replace(source, match =>
            $"[[vk::binding({SpirvBindings.GlobalBase + globals[match.Groups[2].Value]}, 0)]]{match.Groups[1].Value}");

    /// <summary>A library module as it is compiled: vector constants as getters, globals bound, BUILD passes' markers and schedules blanked.</summary>
    public static string Prepared(string source, IReadOnlyDictionary<string, int> globals) =>
        WithGlobalBindings(AsGetters(StackLibrary.Prepared(SlangArrows.Lowered(source))), globals);

    /// <summary>The library modules a source imports, in name order.</summary>
    public static IEnumerable<string> Imports(string source) =>
        Import().Matches(source).Select(import => import.Groups[1].Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    /// <summary>The first error in what Slang said.</summary>
    public static string FirstError(string diagnostics)
    {
        string[] lines = diagnostics.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.FirstOrDefault(line => line.Contains("error", StringComparison.Ordinal)) ?? lines.FirstOrDefault() ?? "Slang refused it";
    }
}
