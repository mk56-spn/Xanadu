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

    /// <summary>
    /// The system's pass: one thread for each entity on <paramref name="list"/> (its query, as the last group's end filled
    /// it), the body run on its components and what it writes put back.
    /// </summary>
    public string Pass(string list, string owner)
    {
        var code = new StringBuilder();
        code.Append($"[Pass(over: {list})]\nvoid {Name}(uint k)\n{{\n    Entity entity = {list}[k];\n    uint index = entity.index;\n");
        var arguments = new List<string>();
        foreach (WorldParam p in Params)
        {
            switch (p.Mode)
            {
                case WorldMode.Entity:
                    arguments.Add("entity");
                    break;
                case WorldMode.In:
                    arguments.Add($"{BuildWorld.Column(p.Type, owner)}[index]");
                    break;
                case WorldMode.Out:
                    code.Append($"    {p.Type} {p.Name};\n");
                    arguments.Add(p.Name);
                    break;
                default:
                    code.Append($"    {p.Type} {p.Name} = {BuildWorld.Column(p.Type, owner)}[index];\n");
                    arguments.Add(p.Name);
                    break;
            }
        }

        code.Append($"    {BodyName}({string.Join(", ", arguments)});\n");
        foreach (WorldParam p in Params.Where(p => p.Mode is WorldMode.Out or WorldMode.InOut))
            code.Append($"    {BuildWorld.Column(p.Type, owner)}[index] = {p.Name};\n");
        return code.Append("}\n\n").ToString();
    }
}
