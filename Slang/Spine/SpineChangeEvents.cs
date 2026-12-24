using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>One consumed built-in structural-change event stream: what it watches, its display name and its generated code key.</summary>
public sealed record SpineChangeStream(ChangeEventKind Kind, string? Subject, string Display, string Code);

/// <summary>
/// Structural-change events on the Spine (Docs/xslang/spine.md §9.4g): built-in streams raised by command playback when an
/// entity becomes alive or dies, or a component or tag enters or leaves an entity. A stream exists only when some system
/// consumes it (<c>each event a of Added&lt;Health&gt;</c>); a program with no consumer pays nothing. This class names the
/// consumed streams, works out which recording steps can raise each one (so the order edges are exact) and builds the
/// playback snippets that emit them.
/// </summary>
public static class SpineChangeEvents
{
    /// <summary>The frame <c>step</c> a playback runs under when it must not raise change events (the carry/restore playback).</summary>
    public const uint SuppressedStep = 0x80000000u;

    /// <summary>The display name of a built-in change domain, as the event stream's <see cref="SpineEventSlot.Name"/> reads.</summary>
    public static string DisplayName(ChangeEventDomain domain) => DisplayName(domain.Kind, domain.Subject);

    /// <summary>The display name of a change stream: <c>Spawned</c>, <c>Added&lt;Health&gt;</c>, <c>TagRemoved&lt;Frozen&gt;</c>, …</summary>
    public static string DisplayName(ChangeEventKind kind, string? subject) => kind switch
    {
        ChangeEventKind.Spawned => "Spawned",
        ChangeEventKind.Despawned => "Despawned",
        ChangeEventKind.Added => $"Added<{subject}>",
        ChangeEventKind.Removed => $"Removed<{subject}>",
        ChangeEventKind.TagAdded => $"TagAdded<{subject}>",
        ChangeEventKind.TagRemoved => $"TagRemoved<{subject}>",
        ChangeEventKind.RelationAdded => $"RelationAdded<{subject}>",
        ChangeEventKind.RelationRemoved => $"RelationRemoved<{subject}>",
        _ => kind.ToString(),
    };

    /// <summary>The change streams consumed by the program's systems, in a fixed order (kind, then subject).</summary>
    internal static IReadOnlyList<SpineChangeStream> Streams(SpineIr ir)
    {
        var keys = new HashSet<(ChangeEventKind Kind, string? Subject)>();
        foreach (SpineDoll1System system in ir.Doll1Systems)
            if (system.Domain is ChangeEventDomain domain)
                keys.Add((domain.Kind, domain.Subject));
        if (keys.Count == 0)
            return [];
        var taken = new HashSet<string>(ir.Events.Select(evt => evt.Name), StringComparer.Ordinal);
        List<SpineChangeStream> streams = [];
        foreach ((ChangeEventKind kind, string? subject) in keys.OrderBy(k => (int)k.Kind).ThenBy(k => k.Subject ?? "", StringComparer.Ordinal))
        {
            string code = BaseCode(kind, subject);
            while (taken.Contains(code) || taken.Contains($"_spineChangeEvent_{code}"))
                code += "_";
            taken.Add(code);
            taken.Add($"_spineChangeEvent_{code}");
            streams.Add(new SpineChangeStream(kind, subject, DisplayName(kind, subject), code));
        }
        return streams;
    }

    private static string BaseCode(ChangeEventKind kind, string? subject) => kind switch
    {
        ChangeEventKind.Spawned => "Spawned",
        ChangeEventKind.Despawned => "Despawned",
        ChangeEventKind.Added => $"Added_{subject}",
        ChangeEventKind.Removed => $"Removed_{subject}",
        ChangeEventKind.TagAdded => $"TagAdded_{subject}",
        ChangeEventKind.TagRemoved => $"TagRemoved_{subject}",
        ChangeEventKind.RelationAdded => $"RelationAdded_{subject}",
        ChangeEventKind.RelationRemoved => $"RelationRemoved_{subject}",
        _ => kind.ToString(),
    };

    /// <summary>What a key is asked for the subject by (<see cref="SpineKinds"/>), or the relation's ordinal for a relation stream; throws when undeclared.</summary>
    internal static uint? Subject(SpineIr ir, SpineChangeStream stream, IReadOnlyList<SpineComponentSlot> components, IReadOnlyList<SpineTagBit> tags, IReadOnlyList<SpinePrefabSlot> prefabs)
    {
        if (stream.Subject is not { } subject)
            return null;
        if (ChangeEvents.IsRelation(stream.Kind))
        {
            for (int i = 0; i < ir.Relations.Count; i++)
                if (ir.Relations[i].Name == subject)
                    return (uint)i;
            throw new XsError("spine", 0, $"{stream.Display}: {subject} isn't a relation of the plan");
        }
        return SpineKinds.Of(components, tags, prefabs, subject)
            ?? throw new XsError("spine", 0, $"change event {stream.Display} names {subject}, which isn't a component, tag or prefab of the plan");
    }

    /// <summary>What structural changes each recording step can record, by the step's name.</summary>
    internal static IReadOnlyDictionary<string, SpineEffects> Effects(SpineIr ir)
    {
        HashSet<string> components = [.. ir.Components.Select(c => c.Name)];
        HashSet<string> tags = [.. ir.Tags.Select(t => t.Name), .. ir.Prefabs.Select(p => p.Name)];
        HashSet<string> relations = [.. ir.Relations.Select(r => r.Name)];
        HashSet<string> linkRelations = [.. ir.Relations.Where(r => r.IsLink).Select(r => r.Name)];
        HashSet<string> links = [.. ir.Components.Where(c => c.Index == ComponentIndexKind.Link).Select(c => c.Name)];
        Dictionary<string, SpineEffects> helpers = [];
        List<(string Name, string Text)> functions = [];
        foreach (SpineHelper helper in ir.Helpers)
        {
            string text = helper.Text;
            List<string> names = DeclaredNames(Lexer.Read(text, "<helper>"));
            if (names.Count == 0)
                continue;
            SpineEffects own = Scan(text, components, tags, relations);
            foreach (string name in names)
            {
                functions.Add((name, text));
                if (helpers.TryGetValue(name, out SpineEffects? had))
                    had.Merge(own);
                else
                    helpers[name] = Clone(own);
            }
        }
        for (int round = 0; round < 16; round++)
        {
            bool changed = false;
            foreach ((string name, string text) in functions)
                foreach (XsToken token in Lexer.Read(text, "<helper>"))
                    if (token.IsWord && helpers.TryGetValue(token.Text, out SpineEffects? called) && called != helpers[name])
                        changed |= helpers[name].Merge(called);
            if (!changed)
                break;
        }

        Dictionary<string, SpineEffects> systems = new(StringComparer.Ordinal);
        foreach (SpineDoll1System system in ir.Doll1Systems)
        {
            SpineEffects effects = Scan(system.BodyText, components, tags, relations);
            if (system.Domain is EntityDomain each)
                foreach (Column column in each.Columns)
                    if (column.Access == Access.Out)
                        effects.Adds.Add(column.Type);
            foreach (XsToken token in Lexer.Read(system.BodyText, "<effects>"))
                if (token.IsWord && helpers.TryGetValue(token.Text, out SpineEffects? called))
                    effects.Merge(called);
            // A despawn strips link components aimed at it from live entities (SpinePlaybackLinks), and drops link
            // relation rows aimed at it from live owners.
            if (effects.Despawn)
            {
                foreach (string link in links)
                    effects.Removes.Add(link);
                foreach (string relation in linkRelations)
                    effects.RelationRemoves.Add(relation);
            }
            // What a prefab makes is all its bases make too.
            effects.Adds.UnionWith([.. effects.Adds.SelectMany(ir.WithBases)]);
            systems[system.Name] = effects;
        }
        // The scene step records spawns, components, tags and relations of every saved kind through helpers no scan sees.
        if (systems.TryGetValue(SpineScene.Step, out SpineEffects? scene))
        {
            scene.Spawn = true;
            scene.AllShape = true;
            foreach (SpineRelation relation in ir.Relations)
                scene.RelationAdds.Add(relation.Name);
        }
        // The edit step (the IDE's builds) can make, delete and reshape anything, and add or drop any relation row.
        if (systems.TryGetValue(SpineEdits.Step, out SpineEffects? edit))
        {
            edit.Spawn = true;
            edit.Despawn = true;
            edit.AllShape = true;
            foreach (SpineRelation relation in ir.Relations)
            {
                edit.RelationAdds.Add(relation.Name);
                edit.RelationRemoves.Add(relation.Name);
            }
        }
        return systems;
    }

    private static SpineEffects Clone(SpineEffects effects)
    {
        var copy = new SpineEffects();
        copy.Merge(effects);
        return copy;
    }

    /// <summary>The structural effects named in <paramref name="text"/> by its own tokens (helpers aren't followed here).</summary>
    internal static SpineEffects Scan(string text, IReadOnlySet<string> components, IReadOnlySet<string> tags, IReadOnlySet<string> relations)
    {
        var effects = new SpineEffects();
        List<XsToken> tokens;
        try
        {
            tokens = Lexer.Read(text, "<effects>");
        }
        catch (XsError)
        {
            return effects;
        }
        for (int k = 0; k < tokens.Count; k++)
        {
            XsToken token = tokens[k];
            if (!token.IsWord)
                continue;
            bool afterDot = k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->"));
            if (afterDot)
                continue;
            if (token.Text == "spawn")
            {
                effects.Spawn = true;
            }
            else if (token.Text == "despawn" && FindStop(tokens, k + 1, ";") < tokens.Count)
            {
                effects.Despawn = true;
            }
            else if (token.Text == "add" && k + 1 < tokens.Count && TryFindTopLevel(tokens, k + 1, "to", ";", out int toIdx, out _))
            {
                string payload = text[tokens[k + 1].Start..tokens[toIdx].Start].Trim();
                int paren = payload.IndexOf('(');
                string head = paren >= 0 ? payload[..paren].Trim() : payload.Trim();
                if (relations.Contains(head))
                    effects.RelationAdds.Add(head);
                else if (components.Contains(head))
                    effects.Adds.Add(head);
                else if (tags.Contains(head))
                    effects.Adds.Add(head);
            }
            else if (token.Text == "remove" && k + 1 < tokens.Count && TryFindTopLevel(tokens, k + 1, "from", ";", out int fromIdx, out _))
            {
                string what = text[tokens[k + 1].Start..tokens[fromIdx].Start].Trim();
                int bracket = what.IndexOfAny(['[', '(', ' ', '\t']);
                string head = bracket >= 0 ? what[..bracket].Trim() : what;
                if (relations.Contains(head))
                    effects.RelationRemoves.Add(head);
                else if (components.Contains(what) || tags.Contains(what))
                    effects.Removes.Add(what);
            }
            else if (token.Text == "set" && k + 4 < tokens.Count && tokens[k + 1].Is("<") && tokens[k + 2].IsWord
                     && tokens[k + 3].Is(">") && tokens[k + 4].Is("(") && components.Contains(tokens[k + 2].Text))
            {
                effects.Adds.Add(tokens[k + 2].Text);
            }
            else if (token.Text == "_spineCpuWrite")
            {
                // The CPU mirror adds and removes any kind, and its first component materialises a CPU entity.
                effects.AllShape = true;
                effects.Spawn = true;
            }
        }
        return effects;
    }

    /// <summary>Helper functions' declared names (a word before a parameter list, after a return type), from its tokens.</summary>
    private static List<string> DeclaredNames(List<XsToken> tokens)
    {
        List<string> names = [];
        string[] skip = ["if", "for", "while", "switch", "return", "sizeof", "alignof", "catch", "struct", "enum", "interface", "else", "add", "remove", "emit"];
        for (int k = 1; k + 1 < tokens.Count; k++)
        {
            if (!tokens[k].IsWord || !tokens[k + 1].Is("(") || !tokens[k - 1].IsWord)
                continue;
            if (Array.IndexOf(skip, tokens[k].Text) >= 0 || Array.IndexOf(skip, tokens[k - 1].Text) >= 0)
                continue;
            if (tokens[k - 1].Is(".") || tokens[k - 1].Is("->"))
                continue;
            names.Add(tokens[k].Text);
        }
        return names;
    }

    private static int FindStop(List<XsToken> tokens, int from, string stop)
    {
        int depth = 0;
        for (int k = from; k < tokens.Count; k++)
        {
            XsToken t = tokens[k];
            if (depth == 0 && t.Is(stop))
                return k;
            depth += t.Is("(") || t.Is("[") || t.Is("{") ? 1 : t.Is(")") || t.Is("]") || t.Is("}") ? -1 : 0;
        }
        return tokens.Count;
    }

    private static bool TryFindTopLevel(List<XsToken> tokens, int from, string keyword, string end, out int keyIdx, out int endIdx)
    {
        keyIdx = -1;
        endIdx = -1;
        int depth = 0;
        for (int k = from; k < tokens.Count; k++)
        {
            XsToken t = tokens[k];
            if (depth == 0)
            {
                if (keyIdx < 0 && t.Is(keyword))
                    keyIdx = k;
                else if (t.Is(end))
                {
                    endIdx = k;
                    return keyIdx >= 0;
                }
            }
            depth += t.Is("(") || t.Is("[") || t.Is("{") ? 1 : t.Is(")") || t.Is("]") || t.Is("}") ? -1 : 0;
        }
        return false;
    }
}

/// <summary>Which structural changes one step's body can record (an over-approximation: every branch counts).</summary>
internal sealed class SpineEffects
{
    public bool Spawn { get; set; }
    public bool Despawn { get; set; }
    public bool AllShape { get; set; }
    public HashSet<string> Adds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Removes { get; } = new(StringComparer.Ordinal);
    public HashSet<string> RelationAdds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> RelationRemoves { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether playback after this step can raise <paramref name="stream"/>.</summary>
    public bool CanRaise(SpineChangeStream stream) => stream.Kind switch
    {
        ChangeEventKind.Spawned => Spawn,
        ChangeEventKind.Despawned => Despawn,
        ChangeEventKind.Added or ChangeEventKind.TagAdded => AllShape || Adds.Contains(stream.Subject ?? ""),
        ChangeEventKind.Removed or ChangeEventKind.TagRemoved => AllShape || Removes.Contains(stream.Subject ?? ""),
        ChangeEventKind.RelationAdded => RelationAdds.Contains(stream.Subject ?? ""),
        ChangeEventKind.RelationRemoved => RelationRemoves.Contains(stream.Subject ?? ""),
        _ => false,
    };

    /// <summary>Adds <paramref name="other"/>'s effects to these; true when anything was added.</summary>
    public bool Merge(SpineEffects other)
    {
        bool changed = false;
        if (other.Spawn && !Spawn) { Spawn = true; changed = true; }
        if (other.Despawn && !Despawn) { Despawn = true; changed = true; }
        if (other.AllShape && !AllShape) { AllShape = true; changed = true; }
        foreach (string add in other.Adds)
            changed |= Adds.Add(add);
        foreach (string remove in other.Removes)
            changed |= Removes.Add(remove);
        foreach (string add in other.RelationAdds)
            changed |= RelationAdds.Add(add);
        foreach (string remove in other.RelationRemoves)
            changed |= RelationRemoves.Add(remove);
        return changed;
    }
}
