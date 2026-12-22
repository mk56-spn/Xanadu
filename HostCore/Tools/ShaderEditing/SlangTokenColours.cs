using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The Slang editor's colour per kind of token: the code theme's (<see cref="UiCodeColours"/>).</summary>
internal static class SlangTokenColours
{
    private static readonly Dictionary<TokenKind, Color> Colours = new()
    {
        [TokenKind.Plain] = UiCodeRole.Plain,
        [TokenKind.Keyword] = UiCodeRole.Keyword,
        [TokenKind.Type] = UiCodeRole.Type,
        [TokenKind.Width2] = UiCodeRole.Type2,
        [TokenKind.Width3] = UiCodeRole.Type3,
        [TokenKind.Width4] = UiCodeRole.Type4,
        [TokenKind.LibraryType] = UiCodeRole.LibraryType,
        [TokenKind.CodeType] = UiCodeRole.OwnType,
        [TokenKind.Namespace] = UiCodeRole.Namespace,
        [TokenKind.Function] = UiCodeRole.Function,
        [TokenKind.System] = UiCodeRole.System,
        [TokenKind.Fragment] = UiCodeRole.Fragment,
        [TokenKind.Number] = UiCodeRole.Number,
        [TokenKind.Text] = UiCodeRole.String,
        [TokenKind.Attribute] = UiCodeRole.Attribute,
        [TokenKind.LibraryAttribute] = UiCodeRole.LibraryAttribute,
        [TokenKind.Comment] = UiCodeRole.Comment,
        [TokenKind.LibraryConstant] = UiCodeRole.LibraryConstant,
        [TokenKind.Variable] = UiCodeRole.Variable,
        [TokenKind.Member] = UiCodeRole.Member,
        [TokenKind.Unknown] = UiRole.Bad,
    };

    public static Color Of(TokenKind kind) => Colours[kind];
}
