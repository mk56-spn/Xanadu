namespace XSlang.Frames;

/// <summary>
/// Singletons' first values (§5.4, §7): what a module's first-values step sets. A world remembers each one it has had by a
/// word of its own, a field of <c>_spineMade_module</c>, named for the singleton and the field (with its type) or part it
/// is for. Carried across an edit by name as any singleton is, the words leave the step only what the edit added: a new
/// field starts at its first value while the others keep theirs, a new singleton's entity is made, and a part added to one
/// is added to its entity.
/// </summary>
/// <param name="Struct">The words' declaration; null when the module has only working memory, set again every time.</param>
internal sealed record FrameFirstValues(string Type, string Buffer, string? Struct, string Body, int Line)
{
    public static FrameFirstValues? Of(FrameProgram program, FrameModule module, string name)
    {
        (string type, string buffer) = ($"_SpineMade_{name}", FrameCompiler.MadePrefix + name);
        List<string> words = [];
        string Unmade(string word)
        {
            words.Add(word);
            return $"{buffer}[0].{word}";
        }

        var body = new System.Text.StringBuilder();
        SingletonItem[] singletons = [.. module.File.Items.OfType<SingletonItem>()];
        // The entities before the fields: a part's word is found by its number.
        foreach (SingletonItem s in singletons.Where(s => s.Fields.Count == 0))
        {
            body.Append(body.Length == 0 ? $" {FrameCompiler.FirstParts}({buffer}) {{" : "").Append($" spawn {FrameSingletons.Rows(s).First()};");
            words.Add(s.Name);
            foreach (string part in FrameCommands.Parts(program, program.Type(module, s.Name)!, []))
            {
                body.Append($" add {part} to it;");
                words.Add($"{s.Name}__{part.Split('(')[0]}");
            }
        }

        if (body.Length > 0)
            body.Append(" }");
        foreach (SingletonItem s in singletons.Where(s => s.Fields.Count > 0))
        {
            if (s.Scratch && s.Fields.Any(f => f.Initial is not null))
                body.Append(string.Concat(FrameSingletons.Rows(s).Select(row => $" {row} = {FrameSingletons.First(s.Name)}();")));
            else if (!s.Scratch)
                foreach (SingletonField f in s.Fields.Where(f => f.Initial is not null))
                {
                    string had = Unmade($"{s.Name}__{f.Name}__{Word(f.Type)}{(f.Size is null ? "" : $"_{Word(f.Size)}")}");
                    body.Append($" if ({had} == 0u) {{ {had} = 1u;{string.Concat(FrameSingletons.Rows(s).Select(row => $" {row}.{f.Name} = {FrameSingletons.First(s.Name)}().{f.Name};"))} }}");
                }
        }

        return body.Length == 0 ? null : new FrameFirstValues(type, buffer,
            words.Count == 0 ? null : $"struct {type} {{{string.Concat(words.Select(w => $" uint {w};"))} }};", body.ToString(), singletons[0].Line);
    }

    private static string Word(string text) => string.Concat(text.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
}
