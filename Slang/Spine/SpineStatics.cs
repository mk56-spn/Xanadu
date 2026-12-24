using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The names that hold still through a frame: the plan's uniforms (the CPU sets them between frames), its inboxes'
/// counts (uploaded before the first step), its constants, <c>screenSize</c> and plain arithmetic. A system's
/// <c>when</c> and count that read only these come out the same at any point of the frame, so its args can be worked
/// out with the batched ones (<see cref="SpineDispatch.Batched"/>); one that reads a list some step writes cannot.
/// </summary>
internal sealed partial class SpineStatics
{
    private static readonly HashSet<string> Arithmetic = ["min", "max", "clamp", "abs", "uint", "int", "float", "true", "false", "screenSize", "x", "y"];

    private readonly HashSet<string> _names;
    private readonly HashSet<string> _inboxes;
    private readonly HashSet<string> _constants = [];

    public SpineStatics(SpineIr ir)
    {
        _inboxes = [.. ir.Inboxes.Select(inbox => inbox.Name)];
        _names = [.. ir.Uniforms.Select(uniform => uniform.Name)];
        foreach (SpineHelper helper in ir.Helpers)
            foreach (Match m in Constant().Matches(helper.Text))
                _constants.Add(m.Groups[1].Value);
        _names.UnionWith(_constants);
    }

    /// <summary>Whether <paramref name="expression"/> comes out the same in every frame of a world: constants and arithmetic.</summary>
    public bool Fixed(string expression) =>
        Name().Matches(Number().Replace(expression, " ")).All(m => m.Groups[2].Length == 0 && m.Groups[1].Value is var name && name != "screenSize" && (_constants.Contains(name) || Arithmetic.Contains(name)));

    /// <summary>Whether <paramref name="expression"/> reads only what holds still through a frame.</summary>
    public bool Holds(string expression)
    {
        foreach (Match m in Name().Matches(Number().Replace(expression, " ")))
        {
            string name = m.Groups[1].Value, member = m.Groups[2].Value;
            if (_inboxes.Contains(name) && member == "count")
                continue;
            if (!_names.Contains(name) && !Arithmetic.Contains(name))
                return false;
            if (member.Length > 0 && name != "screenSize")
                return false;
        }

        return true;
    }

    [GeneratedRegex(@"\bconst\s+[\w<>]+\s+(\w+)\s*=")]
    private static partial Regex Constant();

    [GeneratedRegex(@"\b\d[\w.]*")]
    private static partial Regex Number();

    /// <summary>A name and, when one follows a dot, its member.</summary>
    [GeneratedRegex(@"([A-Za-z_]\w*)(?:\s*\.\s*([A-Za-z_]\w*))?")]
    private static partial Regex Name();
}
