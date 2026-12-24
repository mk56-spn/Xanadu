using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// Systems that run over what was written since they last ran (Docs/xslang/frame-lists.md §7.9): <c>void S([Changed] Position p)</c>. Each call of
/// one stands under a test of its own, which the back end's <c>_spineChangedDue_k</c> answers: nothing written, nothing run.
/// </summary>
internal static class FrameChanges
{
    /// <summary>The components a system watches, by their names in the program.</summary>
    public static IReadOnlyList<string> Of(FrameFunction system) =>
        system.Shape is { } shape ? [.. shape.Params.Where(p => p.Param.Changed && p.Type is not null).Select(p => p.Type!.Name).Distinct()] : [];

    /// <summary>A watching system's number, the same for each of its calls; null for one that watches nothing.</summary>
    public static int? Number(FrameProgram program, FrameFunction system) =>
        Of(system).Count == 0 ? null : program.Functions.Where(f => f.Role == FunctionRole.System && Of(f).Count > 0).ToList().IndexOf(system);

    /// <summary>The test a call of a watching system stands under, and the branch its call takes; null for any other system.</summary>
    public static Gate? Due(FrameProgram program, FrameFunction system, FrameFunction list, string path, Gate? gate, int line)
    {
        if (Number(program, system) is not { } number)
            return null;
        var test = new FlatTest($"{path}/changed", new Condition($"_spineChangedDue_{number}()", [], line), false, null, new Dictionary<string, uint>(), gate, line, list);
        return new Gate(test, ["true"], false, gate, 1u);
    }

    /// <summary>Why a parameter can't be <c>[Changed]</c>; null when it can.</summary>
    public static string? Problem(ParamUse use, Runs runs, string returns) =>
        use.Param.Mode == ParamMode.Out || use.Role is not (ParamRole.Read or ParamRole.Write) ? $"[Changed] is on a component the system reads, not on '{use.Param.Type}'"
        : runs != Runs.Entities ? "[Changed] is for a system that runs over entities"
        : returns != "void" ? "a system with [Changed] doesn't always run, so it gives nothing back: make it void"
        : null;

    /// <summary>Whether a program switches entities whole off, which every system then asks of its rows.</summary>
    public static bool SwitchesEntities(FrameProgram program) => program.Modules.Any(m =>
    {
        IReadOnlyList<Token> tokens = m.File.Tokens;
        for (int k = 0; k + 1 < tokens.Count; k++)
            if ((tokens[k].Is("switchOff") || tokens[k].Is("switchOn") || tokens[k].Is("isOff")) && tokens[k + 1].Is("("))
                return true;
        return false;
    });

    /// <summary>What a function switches off by name can be: a component or a tag that says so.</summary>
    public static void Check(FrameProgram program, FrameFunction function)
    {
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        for (int k = function.Item.BodyTokens.Start.Value; k + 2 < function.Item.BodyTokens.End.Value; k++)
        {
            if (!tokens[k].Is("switchOff") && !tokens[k].Is("switchOn") && !tokens[k].Is("isOff") || !tokens[k + 1].Is("<"))
                continue;
            string name = string.Concat(tokens.Skip(k + 2).TakeWhile(t => !t.Is(">") && !t.Is("(")).Select(t => t.Text));
            FrameType? type = program.Type(function.Module, name);
            if (type is not { Kind: TypeKind.Component or TypeKind.Tag })
                program.Problem(function.Module, tokens[k].Line, $"{function.Name}: {tokens[k].Text}<{name}> takes a component or a tag");
            else if (type.Item?.AttributeList.All(a => a.Name != "CanSwitch") == true)
                program.Problem(function.Module, tokens[k].Line, $"{function.Name}: {name} can't be switched off: write '[CanSwitch]' before its declaration");
        }
    }

    /// <summary>The components as the back end takes them: those some system watches, marked.</summary>
    public static IReadOnlyList<SpineComponent> Marked(FrameProgram program, IReadOnlyList<SpineComponent> components)
    {
        HashSet<string> watched = [.. program.Functions.Where(f => f.Role == FunctionRole.System).SelectMany(Of)];
        return watched.Count == 0 ? components : [.. components.Select(c => watched.Contains(c.Name) ? c with { Watched = true } : c)];
    }
}
