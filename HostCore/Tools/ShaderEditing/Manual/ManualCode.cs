using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>A file of the reader's project, and its declarations.</summary>
internal sealed record ManualFile(string Label, string[] Lines, IReadOnlyList<OutlineEntry> Outline)
{
    public static ManualFile Of(string label, string text) => new(label, text.ReplaceLineEndings("\n").Split('\n'), SlangOutline.Find(text));

    public string ShortName => Label[(Label.LastIndexOf('/') + 1)..];
}

/// <summary>What a declaration is, which is also the page that explains it.</summary>
internal enum ManualKind { System, List, Helper, Look, Component, Prefab, Singleton, Event, Other }

/// <summary>What a parameter of a system asks for.</summary>
internal enum ManualAsk { Entity, Reads, Writes, Has, HasNot, Events, Number, Pixel }

internal sealed record ManualParameter(string Text, ManualAsk Ask, string Type, string Name);

/// <summary>
/// A declaration of the reader's own code as the Manual talks about it: what kind it is, what it asks for, and what its body
/// does with each. It reads the text alone, so it answers while the code doesn't compile.
/// </summary>
internal sealed partial class ManualDeclaration
{
    [GeneratedRegex(@"^(?:\[[^\]]*\]\s*)*(?:public\s+)?(\w+)\s+(\w+)")]
    private static partial Regex Head();

    [GeneratedRegex(@"\bcmd\.(\w+)")]
    private static partial Regex Command();

    [GeneratedRegex(@"\.(\w+)\s*(=(?!=)|\+=|-=|\*=|/=|\+\+|--)?")]
    private static partial Regex Member();

    [GeneratedRegex(@"^(?:\w+\.)*(\w+)$")]
    private static partial Regex LastName();

    public ManualFile File { get; }
    public OutlineEntry Entry { get; }
    public ManualKind Kind { get; }

    /// <summary>Its first line up to its body, on one line.</summary>
    public string Header { get; }
    public IReadOnlyList<ManualParameter> Parameters { get; } = [];

    /// <summary>The commands its body gives, each once.</summary>
    public IReadOnlyList<string> Commands { get; }

    public ManualDeclaration(ManualFile file, OutlineEntry entry)
    {
        (File, Entry) = (file, entry);
        string text = string.Join('\n', file.Lines[entry.FirstLine..(Math.Min(entry.LastLine, file.Lines.Length - 1) + 1)]);
        // Its comments stand before it: the declaration starts after the last of them.
        text = string.Join('\n', text.Split('\n').SkipWhile(line => line.TrimStart().StartsWith("//") || line.Trim().Length == 0));
        int body = text.IndexOf('{'), end = text.IndexOf(';');
        int cut = body < 0 ? end : end < 0 ? body : Math.Min(body, end);
        Header = Regex.Replace(cut < 0 ? text : text[..cut], @"\s+", " ").Trim();
        Commands = [.. Command().Matches(text).Select(match => match.Groups[1].Value).Distinct()];
        int open = Header.IndexOf('('), close = Header.LastIndexOf(')');
        if (open >= 0 && close > open && !Header.StartsWith("prefab"))
            Parameters = [.. Split(Header[(open + 1)..close]).Select(Parameter)];
        string first = Head().Match(Header).Groups[1].Value;
        Kind = first switch
        {
            "component" or "tag" or "relation" => ManualKind.Component,
            "prefab" => ManualKind.Prefab,
            "singleton" => ManualKind.Singleton,
            "event" => ManualKind.Event,
            _ when Parameters.Any(p => p.Ask == ManualAsk.Pixel) => ManualKind.Look,
            "void" when Header.EndsWith("()") => entry.Name is "Frame" || OnlyCalls(text, body) ? ManualKind.List : ManualKind.System,
            "void" or "bool" when Parameters.Any(p => p.Ask != ManualAsk.Number) && !Header.Contains("inout ") => ManualKind.System,
            _ when open >= 0 => ManualKind.Helper,
            _ => ManualKind.Other,
        };
    }

    /// <summary>The page that explains it (<c>Assets/Manual</c>).</summary>
    public string Page => Kind switch
    {
        ManualKind.List => "frame", ManualKind.Look => "looks", ManualKind.Component => "components", ManualKind.Prefab => "prefabs",
        ManualKind.Singleton => "singletons", ManualKind.Event => "events", ManualKind.System => "systems", _ => "first",
    };

    /// <summary>The components and tags it takes, by their own names.</summary>
    public IEnumerable<string> Types => Parameters.Where(p => p.Ask is ManualAsk.Reads or ManualAsk.Writes or ManualAsk.Has).Select(p => p.Type);

    /// <summary>What it runs for and what it does there, in a sentence each.</summary>
    public (string RunsFor, string Does) Sentences()
    {
        string[] has = [.. Parameters.Where(p => p.Ask is ManualAsk.Reads or ManualAsk.Writes or ManualAsk.Has).Select(p => p.Type)];
        string[] without = [.. Parameters.Where(p => p.Ask == ManualAsk.HasNot).Select(p => p.Type)];
        string[] events = [.. Parameters.Where(p => p.Ask == ManualAsk.Events).Select(p => p.Type)];
        string runs = has.Length + without.Length + events.Length == 0 ? "Once a frame, wherever it is called:"
            : "For every entity" + (has.Length > 0 ? " that has " + And(has) : "") + (without.Length > 0 ? (has.Length > 0 ? " and not " : " without ") + And(without) : "")
              + (events.Length > 0 ? $", in a frame it got {And(events)}" : "") + ":";
        string[] reads = [.. Parameters.Where(p => p.Ask == ManualAsk.Reads).Select(p => p.Type)], writes = [.. Parameters.Where(p => p.Ask == ManualAsk.Writes).Select(p => p.Type)];
        List<string> does = [];
        if (reads.Length > 0)
            does.Add("read its " + And(reads));
        if (writes.Length > 0)
            does.Add("change its " + And(writes));
        if (Commands.Count > 0)
            does.Add("give commands: " + And([.. Commands.Select(command => "cmd." + command)]));
        return (runs, does.Count == 0 ? "do what its body says." : string.Join(", ", does) + ".");
    }

    /// <summary>What its body does with <paramref name="p"/>, with the lines (from 1) it changes it on.</summary>
    public string Use(ManualParameter p, IEnumerable<ManualFile> project)
    {
        var read = new List<string>();
        var set = new List<(string Name, int Line)>();
        for (int line = Entry.Line; p.Name.Length > 0 && line <= Entry.LastLine && line < File.Lines.Length; line++)
            foreach (Match use in Regex.Matches(File.Lines[line].Split("//")[0], $@"\b{p.Name}\b(\.\w+)?\s*(=(?!=)|\+=|-=|\*=|/=|\+\+|--)?"))
                if (use.Groups[1].Success)
                    (use.Groups[2].Success ? null : read)?.Add(use.Groups[1].Value[1..]);
        for (int line = Entry.Line; p.Ask == ManualAsk.Writes && line <= Entry.LastLine && line < File.Lines.Length; line++)
            foreach (Match use in Regex.Matches(File.Lines[line].Split("//")[0], $@"\b{p.Name}\.(\w+)[\w.\[\]]*\s*(=(?!=)|\+=|-=|\*=|/=|\+\+|--)"))
                set.Add((use.Groups[1].Value, line + 1));
        string fields = read.Count > 0 ? "You read its " + And([.. read.Distinct()]) : "";
        switch (p.Ask)
        {
            case ManualAsk.Entity:
                return Commands.Count > 0 ? "The entity itself, to give it commands" : "The entity itself";
            case ManualAsk.Writes:
                string changes = And([.. set.DistinctBy(s => s.Name).Select(s => $"{s.Name} on line {s.Line}")]);
                if (set.Count == 0 && Handed(p.Name) is var (helper, handedAt))
                    return $"You hand it to {helper} on line {handedAt}, to change it there";
                return set.Count == 0 ? "You can change it, and nothing here does" : $"You set its {changes}";
            case ManualAsk.Reads:
                return fields.Length > 0 ? fields : "Read as a whole, or only asked for";
            case ManualAsk.Has:
                return Given(p.Type, project) is var (by, at) ? $"Given by {by}, {at}" : "Only entities that have it";
            case ManualAsk.HasNot:
                return Given(p.Type, project) is var (giver, place) ? $"Not once {giver} gave it, {place}" : "Only entities that don't have it";
            case ManualAsk.Events:
                return "Every one it got this frame, in order";
            case ManualAsk.Pixel:
                return "The pixel being drawn";
            default:
                return "Which one this is, counting from 0";
        }
    }

    /// <summary>The function its body passes <paramref name="name"/> to, and the line (from 1).</summary>
    private (string Helper, int Line)? Handed(string name)
    {
        for (int line = Entry.Line; line <= Entry.LastLine && line < File.Lines.Length; line++)
        {
            // Where the body shares the declaration's line, what is before it is the parameters.
            string text = File.Lines[line].Split("//")[0];
            string body = line == Entry.Line ? text[(text.IndexOf('{') + 1)..] : text;
            if (Regex.Match(body, $@"([\w.]+)\((?:[^();]*,\s*)?{name}\s*[,)]") is { Success: true } call)
                return (call.Groups[1].Value, line + 1);
        }
        return null;
    }

    /// <summary>The first system that gives an entity <paramref name="type"/>.</summary>
    private static (string By, string At)? Given(string type, IEnumerable<ManualFile> project)
    {
        var gives = new Regex($@"\bcmd\.(?:Add|Set)\([^;]*\b{Regex.Escape(type)}\b");
        foreach (ManualFile file in project)
            for (int line = 0; line < file.Lines.Length; line++)
                if (gives.IsMatch(file.Lines[line]) && SlangOutline.At(file.Outline, line) is { } by)
                    return (by.Name, $"{file.ShortName} line {line + 1}");
        return null;
    }

    private static bool OnlyCalls(string text, int body) => body >= 0 && text[(body + 1)..].Split('\n')
        .Select(line => line.Split("//")[0].Trim()).Where(line => line.Length > 0 && line != "}")
        .All(line => Regex.IsMatch(line, @"^(?:if|else|for|switch|case|default|break|[{}]|[\w.]+\([^=]*\);)"));

    private static ManualParameter Parameter(string text)
    {
        string words = text.Split('=')[0].Trim();
        if (words.StartsWith('!'))
            return new(text, ManualAsk.HasNot, Last(words[1..]), "");
        string[] parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
            return new(text, ManualAsk.Has, Last(parts[0]), "");
        string type = parts[^2], name = parts[^1];
        ManualAsk ask = type.EndsWith("[]") ? ManualAsk.Events : type switch
        {
            "Entity" => ManualAsk.Entity, "Pixel" => ManualAsk.Pixel, "uint" or "int" or "float" => ManualAsk.Number,
            _ => parts[0] is "ref" or "out" ? ManualAsk.Writes : ManualAsk.Reads,
        };
        return new(text, ask, Last(type.TrimEnd('[', ']')), name);
    }

    private static string Last(string type) => LastName().Match(type) is { Success: true } match ? match.Groups[1].Value : type;

    private static IEnumerable<string> Split(string list) => list.Split(',').Select(part => part.Trim()).Where(part => part.Length > 0);

    private static string And(string[] words) => words.Length <= 1 ? string.Concat(words) : string.Join(", ", words[..^1]) + " and " + words[^1];
}
