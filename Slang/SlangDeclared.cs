using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// The names the code being edited declares for itself, for their colour: its types (structs, enums, interfaces,
/// typedefs, components, tags) and its globals, everything declared at the top that isn't a function or a type
/// (<c>static const uint CAP</c>, <c>uniform float zoom</c>, <c>list float4 points[N]</c>). A global is marked only where
/// it means the global, so a field or local of the same name stays what it is; a struct's fields are marked as members
/// where they mean the field. Both come from the analysis's links (<see cref="Names"/>), the stack's other files
/// included.
/// </summary>
public sealed class SlangDeclared
{
    public static readonly SlangDeclared None = new();

    public HashSet<string> Types { get; } = [];

    /// <summary>The globals' names, the stack's other files' included.</summary>
    public HashSet<string> Globals { get; } = [];

    /// <summary>Where (line, column) a name means one of the globals.</summary>
    private readonly HashSet<(int Line, int Column)> _globalPlaces = [];

    /// <summary>Where (line, column) a name means a field of one of the code's structs.</summary>
    private readonly HashSet<(int Line, int Column)> _memberPlaces = [];

    /// <param name="elsewhere">The stack's other files, whose globals and types this one may use.</param>
    public static SlangDeclared Find(IReadOnlyList<string> lines, IEnumerable<string>? elsewhere = null) =>
        Find(Names.Of([string.Join('\n', lines), .. elsewhere ?? []]));

    /// <summary>The same of texts already read, the first being the one shown.</summary>
    public static SlangDeclared Find(Names names)
    {
        var found = new SlangDeclared();
        found.Types.UnionWith(names.Types);
        found.Globals.UnionWith(names.Globals);
        found._globalPlaces.UnionWith(names.GlobalPlaces(0).Select(place => (place.Line, place.Column)));
        found._memberPlaces.UnionWith(names.FieldPlaces(0).Select(place => (place.Line, place.Column)));
        return found;
    }

    /// <summary>
    /// A line's tokens with each name that means a global marked <see cref="TokenKind.Global"/> (over a namespace of the
    /// same name: <c>Field field; field.spread</c>), and each bare name that means a struct's field <see cref="TokenKind.Member"/>.
    /// </summary>
    public List<Token> Mark(int line, List<Token> tokens)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind is TokenKind.Plain or TokenKind.Namespace && _globalPlaces.Contains((line, tokens[i].Start)))
                tokens[i] = tokens[i] with { Kind = TokenKind.Global };
            else if (tokens[i].Kind == TokenKind.Plain && _memberPlaces.Contains((line, tokens[i].Start)))
                tokens[i] = tokens[i] with { Kind = TokenKind.Member };
        }

        return tokens;
    }
}
