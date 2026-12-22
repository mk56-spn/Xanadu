using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>
/// Bodies: what each scope declares, an entity under it, its name indexed (<see cref="Named"/>) and linked to the word that
/// declares it: a function's parameters, a body's locals (<c>float x</c>, <c>let x</c>, a for's index), a struct's fields
/// and methods, a function written in a body, and what a system's domain names (<c>px</c>, <c>e</c>, a fragment's input).
/// A name given its value where it is declared is a <see cref="Word.Given"/> use.
/// </summary>
internal sealed class ReadLocals : QuerySystem<SourceText, Label>
{
    /// <summary>Words that stand before a name without being its type: <c>return x;</c>.</summary>
    private static readonly HashSet<string> NotTypes =
    [
        "return", "if", "else", "for", "while", "case", "break", "continue", "discard", "import", "module", "in", "out", "inout", "ref",
        "uniform", "static", "const", "public", "private", "internal", "typedef", "using", "new", "do", "switch", "default",
        "let", "var", "struct", "enum", "interface", "extension", "namespace", "typealias", "throw", "goto",
        "groupshared", "precise", "nointerpolation", "override", "mutating", "inline", "export", "extern", "row_major", "column_major",
    ];

    private static readonly string[] Ends = ["=", ";", ",", ")", "(", "[", ":"];

    protected override void OnUpdate()
    {
        foreach (Entity file in Analysis.Each(Query))
        {
            Entity[] words = Analysis.Words(file);
            Token[] tokens = [.. words.Select(word => word.GetComponent<Lexeme>().Token)];
            for (int k = 0; k < tokens.Length; k++)
            {
                if (Declared(words, tokens, k) is not var (name, type))
                    continue;
                if (words[name].HasComponent<Inside>())
                {
                    Entity scope = words[name].GetComponent<Inside>().Scope;
                    Declare(scope, words[name], KindOf(scope, tokens, name), type);
                    if (name + 1 < tokens.Length && tokens[name + 1].Is("="))
                        words[name].AddTag<Word.Given>();
                }

                // The item of a top-level statement declares only one of its names.
                List<int> others = Others(tokens, name);
                if (others.Count > 0 && !words[name].HasComponent<Inside>())
                    others.Insert(0, name);
                foreach (int more in others)
                {
                    if (words[more].GetIncomingLinks<Declares>().Count == 0)
                        DeclareAnother(file, words, tokens, more, type);
                }
            }

            foreach (Entity item in Analysis.Items(file))
            {
                if (item.GetComponent<Parsed>().Item is SystemItem system)
                    DeclareDomain(system, words, tokens);
                else if (item.GetComponent<Parsed>().Item is Frames.SceneBlockItem scene)
                    DeclarePlaced(file, scene, words, tokens);
            }

            Dictionary<int, Entity> scopes = [];
            foreach (Entity item in Analysis.Items(file))
                Starts(item, scopes);
            for (int k = 1; k + 1 < tokens.Length; k++)
            {
                if (tokens[k].Is("<") && tokens[k - 1].IsWord)
                    DeclareTypeParameters(words, tokens, k, scopes);
            }

            for (int k = 0; k + 1 < tokens.Length; k++)
            {
                if (tokens[k].Is("enum") && tokens[k + 1].IsWord)
                    DeclareCases(words, tokens, k + 2);
            }
        }
    }

    /// <summary>The names after the first in one statement (<c>b</c> and <c>c</c> in <c>uint a = 0, b[2], c;</c>); none in a parameter list, which never reaches a <c>;</c>.</summary>
    private static List<int> Others(Token[] tokens, int name)
    {
        List<int> found = [];
        int depth = 0;
        for (int k = name + 1; k < tokens.Length; k++)
        {
            if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{"))
            {
                if (k == name + 1 && tokens[k].Is("("))
                    return [];
                depth++;
            }
            else if (tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}"))
            {
                if (--depth < 0)
                    return [];
            }
            else if (depth > 0)
                continue;
            else if (tokens[k].Is(";"))
                return found;
            else if (tokens[k].Is(",") && k + 2 < tokens.Length && tokens[k + 1].IsWord && (tokens[k + 2].Is("=") || tokens[k + 2].Is(",") || tokens[k + 2].Is(";") || tokens[k + 2].Is("[")))
                found.Add(k + 1);
        }

        return [];
    }

    /// <summary>Declares a name after the first of its statement: beside it in its scope, or at the file's top level.</summary>
    private void DeclareAnother(Entity file, Entity[] words, Token[] tokens, int name, string? type)
    {
        bool top = !words[name].HasComponent<Inside>();
        Entity scope = top ? file : words[name].GetComponent<Inside>().Scope;
        Declare(scope, words[name], top ? Tags.Get<Kind.Global>() : KindOf(scope, tokens, name), type);
        if (tokens[name + 1].Is("="))
            words[name].AddTag<Word.Given>();
    }

    /// <summary>The name and type word of a declaration whose type starts at <paramref name="k"/>: <c>T name</c>, <c>T&lt;…&gt;[n] name</c>, <c>alias.T name</c>, <c>T* name</c> before one of <see cref="Ends"/>, or <c>let name</c>.</summary>
    private static (int Name, string? Type)? Declared(Entity[] words, Token[] tokens, int k)
    {
        if (tokens[k].Is("fragment") && words[k].Tags.Has<Word.Keyword>()
            && k + 2 < tokens.Length && tokens[k + 1].IsWord && !words[k + 1].Tags.Has<Word.Keyword>() && tokens[k + 2].Is("{"))
            return (k + 1, null);
        if (!tokens[k].IsWord || words[k].Tags.HasAny(Tags.Get<Word.Member, Word.Keyword>()))
            return null;
        if (tokens[k].Is("property"))
            return Property(tokens, k);
        if (tokens[k].Is("let") || tokens[k].Is("var"))
            return k + 1 < tokens.Length && tokens[k + 1].IsWord ? (k + 1, null) : null;
        if (NotTypes.Contains(tokens[k].Text) || (k > 0 && (tokens[k - 1].IsWord && !words[k - 1].Tags.Has<Word.Keyword>() && !NotTypes.Contains(tokens[k - 1].Text))))
            return null;
        int type = k, j = k + 1;
        for (; j + 1 < tokens.Length && tokens[j].Is(".") && tokens[j + 1].IsWord; j += 2)
            type = j + 1;
        if (j < tokens.Length && tokens[j].Is("<"))
            j = Past(tokens, j, "<", ">");
        // T* name is a pointer; a * b, spaced evenly, a product.
        if (j + 1 < tokens.Length && tokens[j].Is("*") && tokens[j].Start == tokens[j - 1].End && tokens[j + 1].Start > tokens[j].End)
            j++;
        while (j < tokens.Length && tokens[j].Is("["))
            j = Past(tokens, j, "[", "]");
        if (j + 1 >= tokens.Length || !tokens[j].IsWord || NotTypes.Contains(tokens[j].Text) || words[j].Tags.Has<Word.Keyword>())
            return null;
        bool fragment = k > 0 && tokens[k - 1].Is("fragment") && tokens[j + 1].Is("{");
        return fragment || Ends.Any(tokens[j + 1].Is) ? (j, tokens[type].Text) : null;
    }

    /// <summary>
    /// Past the bracket closing the one at <paramref name="at"/>; the end when it never closes, or something no type holds
    /// comes first: a <c>; { }</c>, or a <c>&amp;&amp;</c> that makes the <c>&lt;</c> and <c>&gt;</c> comparisons.
    /// </summary>
    private static int Past(Token[] tokens, int at, string open, string close)
    {
        int depth = 0;
        for (int k = at; k < tokens.Length; k++)
        {
            if (tokens[k].Is(";") || tokens[k].Is("{") || tokens[k].Is("}") || tokens[k].Is("&&") || tokens[k].Is("||"))
                return tokens.Length;
            depth += tokens[k].Is(open) ? 1 : tokens[k].Is(close) ? -1 : 0;
            if (depth == 0)
                return k + 1;
        }

        return tokens.Length;
    }

    private static Tags KindOf(Entity scope, Token[] tokens, int name)
    {
        bool call = name + 1 < tokens.Length && tokens[name + 1].Is("(");
        Reach reach = scope.GetComponent<Reach>();
        return call ? Tags.Get<Kind.Function>()
            : scope.Tags.Has<Scope.Struct>() ? Tags.Get<Kind.Field>()
            : scope.Tags.Has<Scope.System>() ? Tags.Get<Kind.Domain>()
            : scope.Tags.Has<Scope.Function>() && tokens[name].Start < reach.Open ? Tags.Get<Kind.Parameter>()
            : (name >= 2 && tokens[name - 2].Is("fragment")) || (name >= 1 && tokens[name - 1].Is("fragment")) ? Tags.Get<Kind.Domain>()
            : Tags.Get<Kind.Local>();
    }

    private void Declare(Entity scope, Entity word, Tags kind, string? type)
    {
        Entity declared = Query.Store.CreateEntity(new Named(word.GetComponent<Lexeme>().Token.Text), new Declares(word));
        declared.AddTags(kind);
        if (type is not null)
            declared.AddComponent(new TypeName(type));
        scope.AddChild(declared);
    }

    /// <summary>An enum's cases, from past its name (<paramref name="from"/>): each name after its body's <c>{</c> or a <c>,</c> at the top of it.</summary>
    private void DeclareCases(Entity[] words, Token[] tokens, int from)
    {
        int open = from;
        while (open < tokens.Length && !tokens[open].Is("{") && !tokens[open].Is(";"))
            open++;
        int depth = 0;
        for (int k = open; k < tokens.Length; k++)
        {
            depth += tokens[k].Is("{") || tokens[k].Is("(") ? 1 : tokens[k].Is("}") || tokens[k].Is(")") ? -1 : 0;
            if (depth == 0)
                return;
            if (depth == 1 && (tokens[k].Is("{") || tokens[k].Is(",")) && k + 1 < tokens.Length && tokens[k + 1].IsWord
                && words[k + 1].HasComponent<Inside>() && words[k + 1].GetIncomingLinks<Declares>().Count == 0)
                Declare(words[k + 1].GetComponent<Inside>().Scope, words[k + 1], Tags.Get<Kind.Case>(), null);
        }
    }

    /// <summary>The entities a scene names: the second of two names before a <c>{</c>.</summary>
    private void DeclarePlaced(Entity file, Frames.SceneBlockItem scene, Entity[] words, Token[] tokens)
    {
        for (int k = 1; k + 1 < tokens.Length && tokens[k].Start < scene.At.End; k++)
        {
            if (tokens[k].Start > scene.At.Start && tokens[k].IsWord && tokens[k + 1].Is("{") && tokens[k - 1].IsWord && !tokens[k - 1].Is("scene"))
                Declare(file, words[k], Tags.Get<Kind.Placed>(), null);
        }
    }

    /// <summary>A property's name and type: the words before its <c>=&gt;</c>, its braces or its <c>;</c>.</summary>
    private static (int Name, string? Type)? Property(Token[] tokens, int property)
    {
        int end = property + 1;
        while (end < tokens.Length && !(tokens[end].Text is "=>" or "{" or ";" or "}"))
            end++;
        return end < tokens.Length && end - property >= 3 && tokens[end - 1].IsWord ? (end - 1, tokens[end - 2].IsWord ? tokens[end - 2].Text : null) : null;
    }

    /// <summary>Every scope under <paramref name="at"/>, by the offset it starts at.</summary>
    private static void Starts(Entity at, Dictionary<int, Entity> scopes)
    {
        foreach (Entity child in at.ChildEntities)
        {
            if (!child.HasComponent<Reach>())
                continue;
            scopes.TryAdd(child.GetComponent<Reach>().Start, child);
            Starts(child, scopes);
        }
    }

    /// <summary>
    /// What a function or a struct is written over, declared in its own scope: each name after the <c>&lt;</c> at
    /// <paramref name="open"/> or a <c>,</c>, when the parameters or the body that follow are a scope's.
    /// </summary>
    private void DeclareTypeParameters(Entity[] words, Token[] tokens, int open, Dictionary<int, Entity> scopes)
    {
        int close = Past(tokens, open, "<", ">"), body = close;
        if (open > 1 && tokens[open - 2].Is("typealias"))
        {
            // An alias has no scope: its types are the same words up to its ;
            HashSet<string> over = [.. Enumerable.Range(open + 1, Math.Max(0, close - open - 2)).Where(k => tokens[k].IsWord && tokens[k - 1].Text is "<" or ",").Select(k => tokens[k].Text)];
            for (int k = open + 1; k < tokens.Length && !tokens[k].Is(";"); k++)
            {
                if (over.Contains(tokens[k].Text))
                    words[k].AddComponent(new Role(WordRole.Type));
            }

            return;
        }

        if (body < tokens.Length && !tokens[body].Is("("))
        {
            if (!tokens[open - 1].Is("extension") && !(open > 1 && tokens[open - 2].Text is "struct" or "interface"))
                return;
            while (body < tokens.Length && !tokens[body].Is("{") && !tokens[body].Is(";"))
                body++;
        }

        if (body >= tokens.Length || !scopes.TryGetValue(tokens[body].Start, out Entity scope))
            return;
        for (int k = open, depth = 0; k + 1 < close; k++)
        {
            depth += tokens[k].Is("<") ? 1 : tokens[k].Is(">") ? -1 : 0;
            if (depth != 1 || !(tokens[k].Is("<") || tokens[k].Is(",")))
                continue;
            int name = tokens[k + 1].Text is "each" or "let" ? k + 2 : k + 1;
            if (name < close && tokens[name].IsWord)
                Declare(scope, words[name], Tags.Get<Kind.TypeParameter>(), null);
        }
    }

    /// <summary>What a system's header names for its body: its domain's index, pixel, entity, row or part, its launch's cell or row, its repeat's round.</summary>
    private void DeclareDomain(SystemItem system, Entity[] words, Token[] tokens)
    {
        List<string?> names =
        [
            system.Domain switch
            {
                IndexDomain index => index.Index,
                HostCopiesDomain copies => copies.Index,
                EntityDomain entity => entity.Entity,
                RowDomain row => row.Row,
                EventDomain evt => evt.Row,
                ChangeEventDomain evt => evt.Row,
                RelationDomain relation => relation.Row,
                PixelDomain pixel => pixel.Pixel,
                MeshletDomain meshlet => meshlet.Part,
                FragmentDomain frag => frag.Pixel,
                CornerDomain corner => corner.Corner,
                _ => null,
            },
            system.Domain switch
            {
                FragmentDomain frag => frag.Entity,
                MeshletDomain meshlet => meshlet.Entity,
                CornerDomain corner => corner.Entity,
                RelationDomain relation => relation.Owner,
                _ => null,
            },
            (system.Domain as CornerDomain)?.Primitive,
            system.Launch switch { Launch grid => grid.Cell, RowLaunch row => row.Row, _ => null },
            system.Repeat?.Round,
        ];
        int open = system.Body.Start - 1;
        int lo = 0, hi = tokens.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (tokens[mid].Start < system.At.Start) lo = mid + 1;
            else hi = mid;
        }
        int first = lo;
        (string? Row, string? Type) typed = system.Domain switch
        {
            EventDomain evt => (evt.Row, evt.Type),
            RelationDomain relation => (relation.Row, relation.Type),
            _ => (null, null),
        };
        foreach (string? name in names)
        {
            if (name is null)
                continue;
            for (int k = first; k < tokens.Length && tokens[k].Start < open; k++)
            {
                if (!tokens[k].IsWord || tokens[k].Text != name)
                    continue;
                if (!words[k].HasComponent<Inside>() || words[k].Tags.Has<Word.Keyword>() || words[k].GetIncomingLinks<Declares>().Count > 0)
                    continue;
                Declare(words[k].GetComponent<Inside>().Scope, words[k], Tags.Get<Kind.Domain>(), name == typed.Row ? typed.Type : null);
                break;
            }
        }
    }
}
