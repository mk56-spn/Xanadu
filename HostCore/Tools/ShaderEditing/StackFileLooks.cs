using Xanadu.Ui.Ecs.Ui;
using Xanadu.Slang;
using Color = Xanadu.Core.Maths.Color;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One of a stack's files as the explorer shows it: its name, the first role its code takes (null for none), and its problems.</summary>
internal readonly record struct FileLook(string Name, StackRole? Role, int Errors, int Warnings);

/// <summary>The colour a stack's file is told apart by: the first role its code takes, shared with its entry names in the code and its passes on the board.</summary>
internal static class StackFileLooks
{
    /// <summary>
    /// The theme category each role is told apart by (<see cref="UiThemeRoles.Categories"/>): deform orange, shade (and a
    /// file with no role, the graph's) pink. The render graph's deform and shade passes take the same.
    /// </summary>
    public static int Category(StackRole? role) => role switch
    {
        StackRole.Deform => 9,
        _ => 6,
    };

    /// <summary>A role's colour in the tools' theme as it looks now (LOOK may have changed it; <see cref="UiThemes.Version"/> counts that).</summary>
    public static Color Colour(StackRole? role) => UiThemes.Default.Category(Category(role));
}
