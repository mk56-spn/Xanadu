using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What the engine's own passes know of the game they run: its kinds' strides and defaults, its queries, its looks, its
/// links (Docs/xslang/spine.md §9.6). They are tables in a buffer (<see cref="SpinePlan.TablesSlot"/>) the game's setup
/// pass writes (<see cref="Fill"/>), and where each table is in it is one of the numbers a plan hands over, so no pass
/// that reads one has anything of the game's compiled into it.
/// </summary>
internal sealed partial class SpineTables(SpineLink link)
{
    /// <summary>The kinds' defaults are after the tables, a row of its stride each; this one says where.</summary>
    private const string Defaults = "Defaults";

    /// <summary>The function that reaches the first table: the number of each watched site's place (<see cref="SpineSites"/>), whose words the setup pass writes at the end.</summary>
    public const string Sites = "_spineSitesOf";

    /// <summary>Where the setup pass writes them.</summary>
    public const string SitesMark = "    // sites\n";

    private readonly StringBuilder _reach = new();
    private readonly List<string> _words = [];
    private readonly StringBuilder _defaults = new();

    /// <summary>The words the tables take, before the defaults.</summary>
    public int Words => SpinePlaces.Sites + ((_words.Count + 3) & ~3);

    /// <summary>
    /// Adds a table and returns the name of the function that reaches it. <paramref name="words"/> are numbers, or
    /// expressions the setup pass works out; a row is <paramref name="width"/> of them, 1, 2 or 4.
    /// </summary>
    public string Add(string name, IEnumerable<string> words, int width = 1)
    {
        while (_words.Count % 4 != 0)
            _words.Add("0u");
        string type = width == 1 ? "uint" : $"uint{width}", at = Offset(name);
        link.Uint(SpineLink.Plan, at, (SpinePlaces.Sites + _words.Count) * 4L, engine: true);
        int before = _words.Count;
        _words.AddRange(words);
        if (_words.Count == before)
            _words.Add("0u");
        _reach.AppendLine($"{type}* _spine{name}() {{ {SpineAbi.SlotAddr(SpinePlan.TablesSlot)} return ({type}*)(_a + uint64_t({at})); }}");
        return $"_spine{name}";
    }

    /// <summary>A number of the game's the engine's passes read: how many rows a table has, how wide one is.</summary>
    public void Number(string name, long value) => link.Uint(SpineLink.Plan, name, value, engine: true);

    /// <summary>Every component's defaults (its fields' <c>= value</c>s, the rest zero), and <c>_spineCpuDefault</c>, which writes a kind's at an address.</summary>
    public void AddDefaults(IReadOnlyList<SpineComponentSlot> components)
    {
        Add(Defaults, components.Select((_, k) => $"_spineDefaultAt{k}"));
        _reach.AppendLine($$"""
            void _spineCpuDefault(uint kind, uint64_t at)
            {
                {{SpineAbi.SlotAddr(SpinePlan.TablesSlot)}}
                uint4* from = (uint4*)(_a + uint64_t(_spine{{Defaults}}()[kind]));
                for (uint w = 0u; w < _spineStrides()[kind] / 16u; w++) ((uint4*)at)[w] = from[w];
            }
            """);
        for (int k = 0; k < components.Count; k++)
        {
            string n = components[k].Name;
            _defaults.AppendLine($"    for (uint w = 0u; w < _spineStride_{n} / 4u; w++) ((uint*)(_a + uint64_t(_spineDefaultAt{k})))[w] = 0u;");
            _defaults.AppendLine($"    {{ {n} d = {{}}; *({n}*)(_a + uint64_t(_spineDefaultAt{k})) = d; }}");
        }
        _places = [.. components.Select((c, k) => k == 0 ? "" : $"_spineDefaultAt{k - 1} + _spineStride_{components[k - 1].Name}")];
    }

    private IReadOnlyList<string> _places = [];

    /// <summary>What reaches the tables, in the plan's module.</summary>
    public string Reach => $"uint* {Sites}() {{ {SpineAbi.SlotAddr(SpinePlan.TablesSlot)} return (uint*)_a; }}\n{SpineSites.Header}{_reach}";

    /// <summary>The numbers of the tables as they are declared before the setup pass, and its lines: a thread a word, then its first thread what is worked out.</summary>
    public (string Declared, string EachThread, string First) Fill()
    {
        var declared = new StringBuilder();
        for (int k = 0; k < _places.Count; k++)
            declared.AppendLine($"static const uint _spineDefaultAt{k} = {(k == 0 ? $"{Words * 4}u" : _places[k])};");
        string Literal(string word) => Known().IsMatch(word) ? word : "0u";
        declared.AppendLine($"static const uint _spineTableWords[{_words.Count + 1}] = {{ {string.Concat(_words.Select(w => Literal(w) + ", "))}0u }};");
        string reach = $"    {SpineAbi.SlotAddr(SpinePlan.TablesSlot)}\n";
        var first = new StringBuilder(reach);
        for (int w = 0; w < _words.Count; w++)
            if (!Known().IsMatch(_words[w]))
                first.AppendLine($"    ((uint*)_a)[{SpinePlaces.Sites + w}] = {_words[w]};");
        return (declared.ToString(), $"    {{ {reach.Trim()} if (i < {_words.Count}u) ((uint*)_a)[{SpinePlaces.Sites}u + i] = _spineTableWords[i]; }}", first.Append(_defaults).Append(SitesMark).ToString());
    }

    /// <summary>Where a field is in its component, as the setup pass works it out.</summary>
    public static string FieldAt(string type, string field) => $"uint(uint64_t(&((({type}*)_a)->{field})) - _a)";

    private static string Offset(string name) => $"_spineTableAt_{name}";

    [GeneratedRegex(@"^(0x[0-9A-Fa-f]+|\d+)u$")]
    private static partial Regex Known();
}
