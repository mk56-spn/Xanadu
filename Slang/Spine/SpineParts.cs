using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A plan's Slang cut into its declarations, so an entry compiles with those it reaches and nothing else, and its cache
/// key is what they say (Docs/xslang/spine.md §9.6): an edit recompiles the entries that reach what it changed. What one
/// declaration reaches is told by the words in it, so it may count one too many and never one too few. A key holds
/// neither comments, spacing nor <c>#line</c>s, and text constants by what they say, not by their numbered names.
/// </summary>
internal sealed partial class SpineParts
{
    /// <summary>One declaration: its text with its <c>#line</c>, the words in it and how often, its size with everything it calls (0 until asked), and its key.</summary>
    private sealed class Part(string text, (int Word, int Count)[] words, string key, int length)
    {
        public string Text => text;
        public (int Word, int Count)[] Words => words;
        public string Key => key;
        public int Length => length;
        public double Weight = -1;
    }

    /// <summary>What an entry compiles with: its declarations' places in order, its key, and how much code it makes.</summary>
    public sealed record Reach(int[] Parts, string Key, double Weight);

    private readonly List<Part> _parts = [];
    private readonly Dictionary<string, int> _words = new(StringComparer.Ordinal);
    /// <summary>By word: the parts that declare it.</summary>
    private readonly List<List<int>?> _declares = [];
    /// <summary>The parts every entry needs: operators, which nothing names.</summary>
    private readonly List<int> _always = [];
    private readonly Dictionary<string, string> _constants = new(StringComparer.Ordinal);

    private readonly SpineSites _sites;

    public SpineParts(IEnumerable<string> sources, SpineLink link)
    {
        _sites = new SpineSites(link);
        foreach (string source in sources)
            Add(source);
    }

    /// <summary>Adds a source's declarations after the others.</summary>
    public void Add(string source)
    {
        foreach (Match m in NumberedConstant().Matches(source))
            _constants[m.Groups["name"].Value] = $"\"{m.Groups["value"].Value}\"";
        int line = -1, at = 0;
        while (SpineLexer.Next(source, ref at, ref line) is { } span)
        {
            var names = new List<string>();
            bool named = SpineLexer.Names(source.AsSpan(span.Start, span.End - span.Start), names);
            string text = Open(source[span.Start..span.End], names.Count > 0 ? names[0] : "operator");
            if (!named)
                _always.Add(_parts.Count);
            foreach (string name in names)
            {
                int word = Word(name);
                (_declares[word] ??= []).Add(_parts.Count);
            }
            (string key, (int, int)[] words) = Read(text, null);
            _parts.Add(new Part(span.Line < 0 ? text + "\n" : $"{LineAt(source, span.Line, span.Start)}{text}\n#line default\n", words, key, text.Length));
        }
    }

    /// <summary>A declaration's or entry's text with its sites' numbers left open (<see cref="SpineSites"/>), each a part of its own.</summary>
    public string Open(string text, string name)
    {
        (text, List<(string Name, string Declared)> numbers) = _sites.Open(text, name);
        foreach ((string number, string declared) in numbers)
        {
            (_declares[Word(number)] ??= []).Add(_parts.Count);
            (string key, (int, int)[] words) = Read(declared, null);
            _parts.Add(new Part(declared, words, key, declared.Length));
        }
        return text;
    }

    /// <summary>The <c>#line</c> for the text at <paramref name="at"/>, counted on from the one at <paramref name="line"/>.</summary>
    private static string LineAt(string source, int line, int at)
    {
        int end = source.IndexOf('\n', line) + 1;
        string[] said = source[line..(end - 1)].Split(' ', 3); // #line, its number, its file
        return $"#line {int.Parse(said[1]) + source.AsSpan(end, at - end).Count('\n')} {said[2]}\n";
    }

    /// <summary>What <paramref name="entry"/>'s text reaches; <paramref name="name"/> (its system's, numbered by its step) is left out of its key.</summary>
    public Reach Of(string entry, string name)
    {
        (string own, (int Word, int Count)[] words) = Read(entry, name);
        int[] parts = Closure(words.Select(w => w.Word), _always);
        var key = new StringBuilder(own);
        foreach (string part in parts.Select(p => _parts[p].Key).Order(StringComparer.Ordinal))
            key.Append(part);
        return new Reach(parts, Hash(key), entry.Length + words.Sum(w => w.Count * Weight(w.Word)));
    }

    /// <summary>The declarations none of <paramref name="reached"/> hold, with what they reach themselves: checked, though nothing calls them.</summary>
    public Reach Rest(IEnumerable<Reach> reached)
    {
        var held = new bool[_parts.Count];
        foreach (Reach r in reached)
            foreach (int p in r.Parts)
                held[p] = true;
        List<int> rest = [.. Enumerable.Range(0, _parts.Count).Where(p => !held[p])];
        int[] parts = Closure([], rest.Concat(_always));
        var key = new StringBuilder();
        foreach (string part in parts.Select(p => _parts[p].Key).Order(StringComparer.Ordinal))
            key.Append(part);
        return new Reach(parts, Hash(key), parts.Sum(p => _parts[p].Length));
    }

    /// <summary>The text of every declaration in any of <paramref name="reaches"/>, in order.</summary>
    public string Text(IEnumerable<Reach> reaches)
    {
        var sb = new StringBuilder(1 << 17);
        foreach (int p in reaches.SelectMany(r => r.Parts).Distinct().Order())
            sb.Append(_parts[p].Text);
        return sb.ToString();
    }

    private int[] Closure(IEnumerable<int> words, IEnumerable<int> parts)
    {
        var seenWords = new bool[_declares.Count];
        var seen = new bool[_parts.Count];
        var next = new Stack<int>();
        void See(int part)
        {
            if (!seen[part])
            {
                seen[part] = true;
                next.Push(part);
            }
        }
        void Say(int word)
        {
            if (seenWords[word])
                return;
            seenWords[word] = true;
            foreach (int part in CollectionsMarshal.AsSpan(_declares[word]))
                See(part);
        }
        foreach (int part in parts)
            See(part);
        foreach (int word in words)
            Say(word);
        while (next.TryPop(out int part))
            foreach ((int word, _) in _parts[part].Words)
                Say(word);
        return [.. Enumerable.Range(0, seen.Length).Where(p => seen[p])];
    }

    /// <summary>The size of what a word stands for with all it calls pasted in, as Slang and the driver do; 0 for a word nothing declares.</summary>
    private double Weight(int word)
    {
        double most = 0;
        if (_declares[word] is not { } parts)
            return 0;
        foreach (int p in parts)
        {
            Part part = _parts[p];
            if (part.Weight < 0)
            {
                part.Weight = 0; // overloads that call each other: a loop by name
                part.Weight = part.Length + part.Words.Sum(w => w.Count * Weight(w.Word));
            }
            most = Math.Max(most, part.Weight);
        }
        return most;
    }

    private int Word(ReadOnlySpan<char> word)
    {
        ref int at = ref CollectionsMarshal.GetValueRefOrAddDefault(_words.GetAlternateLookup<ReadOnlySpan<char>>(), word, out bool known);
        if (!known)
        {
            at = _declares.Count;
            _declares.Add(null);
        }
        return at;
    }

    /// <summary>A text's key and its words, with <paramref name="name"/> read as nameless and its text constants as what they say.</summary>
    private (string Key, (int Word, int Count)[] Words) Read(string text, string? name)
    {
        var counts = new Dictionary<int, int>();
        var said = new StringBuilder(text.Length);
        foreach ((int start, int end, bool word) in SpineLexer.Tokens(text))
        {
            if (!word)
            {
                said.Append(start == end ? " " : text.AsSpan(start, end - start));
                continue;
            }
            ReadOnlySpan<char> s = text.AsSpan(start, end - start);
            if (s[0] == '_' && _constants.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(s, out string? constant))
                said.Append(constant);
            else if (name is not null && s.Contains(name, StringComparison.Ordinal))
                said.Append(s.ToString().Replace(name, "@", StringComparison.Ordinal));
            else
                said.Append(s);
            if (!char.IsAsciiDigit(s[0]))
                CollectionsMarshal.GetValueRefOrAddDefault(counts, Word(s), out _)++;
        }
        return (Hash(said), [.. counts.Select(c => (c.Key, c.Value))]);
    }

    private static string Hash(StringBuilder text) =>
        Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(text.ToString().AsSpan())))[..32];

    /// <summary>A constant the frame lists made of a text or character literal, named in the order they come (<c>FrameStrings</c>).</summary>
    [GeneratedRegex(@"static const \w+ (?<name>_[0-9]\w*) = (?<value>[^;]*);")]
    private static partial Regex NumberedConstant();
}
