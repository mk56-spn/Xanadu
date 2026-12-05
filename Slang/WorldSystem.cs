using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Slang;

/// <summary>How a world system takes a parameter: a component read, written or both, or the entity itself.</summary>
internal enum WorldMode { In, Out, InOut, Entity }

/// <summary>One parameter of a world system.</summary>
internal sealed record WorldParam(WorldMode Mode, string Type, string Name);

/// <summary>
/// A <c>[System]</c> as <see cref="BuildWorld"/> read it: its group, what it reads and writes, and (for one over entities)
/// its query, the components it takes and the tags it asks for or turns away.
/// </summary>
/// <param name="Body">A schedule system's calls (<c>[System(Group)] void name() { … }</c>), on one line, run where the
/// group runs it; null for a system over entities or threads.</param>
internal sealed record WorldSystem(string Name, int Index, string Group, string? PassArgs, WorldParam[] Params, string[] With, string[] Without,
    string? Body = null)
{
    public bool OverEntities => PassArgs is null && Body is null;

    public IEnumerable<string> Writes => Params.Where(p => p.Mode is WorldMode.Out or WorldMode.InOut).Select(p => p.Type);

    public IEnumerable<string> Reads => Params.Where(p => p.Mode is WorldMode.In or WorldMode.InOut).Select(p => p.Type);

    /// <summary>What an entity holds to be taken: every component a parameter names, and the tags of <c>[With]</c>.</summary>
    public string[] Holds => [.. Params.Where(p => p.Mode != WorldMode.Entity).Select(p => p.Type).Concat(With).Distinct()];

    /// <summary>The name the body keeps once the pass takes the system's own.</summary>
    public string BodyName => Name + "System";

    /// <summary>The system's pass as the old path declares it: its <see cref="Wrapper"/> marked to run over the world.</summary>
    public string Pass() => "[Pass(over: world)]\n" + Wrapper();

    /// <summary>
    /// The function the system's pass calls, plain Slang: one thread for each of the world's rows, the body run on those
    /// whose archetype it takes, on their components in their columns, and what it writes put back in place.
    /// </summary>
    public string Wrapper()
    {
        var code = new StringBuilder();
        code.Append($"void {Name}(uint k)\n{{\n    uint2 row = world.row(k);\n");
        code.Append($"    if (!({BuildQueries.Matches("row.y", Holds, Without)})) return;\n");
        code.Append("    Entity entity = world.at(row.x);\n    uint local = world.local(row.y, k);\n");
        var arguments = new List<string>();
        foreach (WorldParam p in Params)
        {
            if (p.Mode == WorldMode.Entity)
            {
                arguments.Add("entity");
                continue;
            }

            code.Append($"    Ptr<{p.Type}> {p.Name}Column = world.column<{p.Type}>(row.y, {p.Type}.id());\n");
            switch (p.Mode)
            {
                case WorldMode.In:
                    arguments.Add($"{p.Name}Column[local]");
                    break;
                case WorldMode.Out:
                    code.Append($"    {p.Type} {p.Name};\n");
                    arguments.Add(p.Name);
                    break;
                default:
                    code.Append($"    {p.Type} {p.Name} = {p.Name}Column[local];\n");
                    arguments.Add(p.Name);
                    break;
            }
        }

        code.Append($"    {BodyName}({string.Join(", ", arguments)});\n");
        foreach (WorldParam p in Params.Where(p => p.Mode is WorldMode.Out or WorldMode.InOut))
            code.Append($"    {p.Name}Column[local] = {p.Name};\n");
        return code.Append("}\n\n").ToString();
    }
}
