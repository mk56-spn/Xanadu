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
    [GeneratedRegex(@"public\s+static\s+const\s+((?:colour|(?:float|int|uint|half|bool)[234](?:x[234])?))\s+(\w+)\s*=\s*([^;]+);")]
    private static partial Regex VectorConstant();

    [GeneratedRegex(@"^\s*(?:__exported\s+)?import\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex Import();

    /// <summary>A stored vector constant as a getter, in the same place on the same lines.</summary>
    public static string AsGetters(string source) =>
        VectorConstant().Replace(source, match =>
            $"public property {match.Groups[1].Value} {match.Groups[2].Value} {{ get {{ return {match.Groups[3].Value}; }} }}");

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
