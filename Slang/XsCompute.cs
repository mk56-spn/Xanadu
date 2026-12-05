using System;
using System.Text;
using XSlang;

namespace Xanadu.Slang;

/// <summary>XSlang systems over numbers (<c>once</c>, <c>each i &lt; n</c>) as compute passes and the functions they call.</summary>
internal static class XsCompute
{
    /// <summary>
    /// <c>once</c> is one thread; <c>each i &lt; n</c> a thread each, n read on the CPU when it can be. With <c>max</c>, the
    /// bound starts that many and the count (read on the GPU) turns the rest away. <c>in groups of k</c> sets the
    /// workgroup: k threads that share <c>groupshared</c> memory and barriers (64 when left out).
    /// </summary>
    public static BuildPass Pass(SystemItem system, int start, Func<BuildConstants> constants, string label)
    {
        (int threads, string over) = system.Domain is IndexDomain index ? (Group(index, start, constants, label, system.Line), index.Most ?? index.Count) : (1, "1");
        return new BuildPass(system.Name, threads, BuildPasses.ParseAt(over, start), null, [], start, start)
        {
            OverName = System.Text.RegularExpressions.Regex.IsMatch(over, @"^\w+$") ? over : null,
        };
    }

    /// <summary>A system over numbers as the function a compute pass calls, every line where it was.</summary>
    public static string Function(XsFile file, SystemItem system, string body)
    {
        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        string index = system.Domain is IndexDomain counted ? counted.Index : "xanaduOnce";
        var text = new StringBuilder($"void {system.Name}(uint {index})").Append(Emit.Blank(header)).Append('{');
        if (system.Domain is IndexDomain { Most: not null } bounded)
            text.Append($" if ({index} >= ({bounded.Count})) return;");
        return text.Append(body).Append('}').ToString();
    }

    private static int Group(IndexDomain index, int start, Func<BuildConstants> constants, string label, int line)
    {
        if (index.Group is null)
            return BuildPasses.PassThreads;
        BuildValue threads = BuildPasses.Evaluate(BuildPasses.ParseAt(index.Group, start), start, constants().Of);
        return threads is { Whole: true, Long: >= 1 and <= 1024 }
            ? (int)threads.Long
            : throw new XsError(label, line, $"a group is 1 to 1024 threads, a whole number the compiler knows; not {index.Group}");
    }
}
