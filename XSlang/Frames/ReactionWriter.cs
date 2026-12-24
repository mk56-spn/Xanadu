using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>
/// The systems a file's reactions lower to: one for each event a scene or prefab listens to, then one for all its fields
/// that moves each toward what holds. Each statement is on a line of its own, made for the line it was written on.
/// </summary>
internal sealed partial class ReactionWriter(XsFile file, FrameModule module, IReadOnlySet<string> singletons)
{
    public const string React = "_react", Letters = "_letters";

    private readonly List<(Reactive One, ReactionLanes Lanes)> _all = [];
    private readonly HashSet<string> _own = [.. file.Items.OfType<FunctionItem>().Select(f => f.Name)];

    private sealed record Written(string Name, string? Reads, HashSet<string> Sends, List<(int From, string Text)> Lines);

    private List<(int From, string Text)> _lines = [];

    /// <summary>What the lowered text names, on the <c>module</c> line.</summary>
    public string Usings => $" using engine.react as {React};{(_all.Any(a => a.Lanes.Letters.Count > 0) ? $" using engine.rich.letters as {Letters};" : "")} ";

    /// <summary>Takes in what reacts; the components its state is in, as members.</summary>
    public string Add(Reactive one)
    {
        // A singleton isn't the entity's: an 'on' writes it as any system does.
        one = one with { Blocks = [.. one.Blocks.Select(b => b with { Steps = [.. b.Steps.Select(s => Own(b, s))] })] };
        var lanes = new ReactionLanes(file.Label, one);
        _all.Add((one, lanes));
        return $"{(lanes.Motions is { } motions ? $" {motions};" : "")}{(lanes.Letters.Count > 0 ? $" {Letters}.Letters;" : "")} ";
    }

    private ReactionStep Own(ReactionBlock block, ReactionStep step)
    {
        if (step is not DriveStep drive || !singletons.Contains(Lane.Split(module, drive.Target).Component))
            return step;
        if (block.Kind != "on" || drive.Flash || drive.Motion is not null)
            throw new XsError(file.Label, drive.Line, $"{drive.Target} is a singleton's: a reaction drives fields of its own entity's components");
        return new StatementStep(drive.Line, $"{drive.Target} {drive.Op} {drive.Value};");
    }

    /// <summary>Every system, those that send an event before those that read it, and the list that calls them.</summary>
    public List<(int From, string Text)> Systems()
    {
        List<Written> events = [], fields = [];
        foreach (IGrouping<string, (Reactive One, ReactionLanes Lanes)> owner in _all.GroupBy(a => a.One.Scene?.Name ?? a.One.Prefab!.Name))
        {
            foreach (string e in owner.SelectMany(o => o.One.Blocks).Where(b => b.Kind == "on").Select(b => b.Header!).Distinct())
                events.Add(System($"_on_{owner.Key}_{e.Replace('.', '_')}", e, [.. owner.Where(o => On(o.One, e).Any())]));
            if (owner.Where(o => o.Lanes.All.Any()).ToList() is { Count: > 0 } driven)
                fields.Add(System($"_react_{owner.Key}", null, driven));
        }

        List<Written> order = [.. Ordered(events), .. fields];
        return [.. order.SelectMany(w => w.Lines),
            (_all[0].One.Line, $"public void {SceneReactions.List}() {{ {string.Concat(order.Select(w => $"{w.Name}(); "))}}}")];
    }

    private static IEnumerable<ReactionBlock> On(Reactive one, string e) => one.Blocks.Where(b => b.Kind == "on" && b.Header == e);

    /// <summary>Each after every other that sends what it reads; events that go round stay as written, and the check of streams tells of them.</summary>
    private static List<Written> Ordered(List<Written> systems)
    {
        List<Written> left = [.. systems], order = [];
        while (left.Count > 0)
        {
            Written next = left.Find(s => !left.Exists(other => other != s && other.Sends.Contains(s.Reads!))) ?? left[0];
            order.Add(next);
            left.Remove(next);
        }

        return order;
    }

    /// <summary>A system for one event, or for the fields when <paramref name="e"/> is null, over a prefab or a scene's numbered entities.</summary>
    private Written System(string name, string? e, List<(Reactive One, ReactionLanes Lanes)> owners)
    {
        _lines = [];
        Reactive first = owners[0].One;
        string number = $"{SceneBlocks.NumberPrefix}{first.Scene?.Name}", heard = e is null ? "" : $", {e}[] events";
        int line = e is null ? first.Line : On(first, e).First().Line;
        Line(line, first.Scene is null ? $"void {name}(Entity self, {first.Prefab!.Name}{heard}) {{" : $"void {name}(Entity self, in {number} _n{heard}) {{");
        // Entities of a scene that has changed since have other numbers.
        if (first.Scene is { } scene)
            Line(line, $"if (_n.shape != {scene.Shape}u) return;");
        if (e is not null)
            Line(line, $"{e} event = events[0];");
        if (first.Scene is not null)
            Line(line, "switch (_n.number) {");
        foreach ((Reactive one, ReactionLanes lanes) in owners)
        {
            if (first.Scene is not null)
                Line(one.Line, $"case {one.Number}u: {{");
            Begin(lanes);
            if (e is null)
                Move(one, lanes);
            else
                foreach (ReactionStep step in On(one, e).SelectMany(b => b.Steps))
                    Happen(lanes, step);
            if (first.Scene is not null)
                Line(one.Line, "break; }");
        }

        Line(line, first.Scene is null ? "}" : "default: break; } }");
        HashSet<string> sends = [.. e is null ? [] : owners.SelectMany(o => On(o.One, e)).SelectMany(b => b.Steps).OfType<StatementStep>()
            .SelectMany(s => Emitted().Matches(s.Text)).Select(m => m.Groups[1].Value)];
        return new Written(name, e, sends, _lines);
    }

    /// <summary>The entity's lanes, their bases taken from the fields the first time and whenever other fields are driven.</summary>
    private void Begin(ReactionLanes lanes)
    {
        if (lanes.Motions is { } motions)
        {
            Line(lanes.Fields[0].Line, $"{motions}* _rm = at<{motions}>(self); if (_rm->hash != {lanes.Hash}u) {{ _rm->hash = {lanes.Hash}u;");
            foreach (Lane lane in lanes.Fields)
                Line(lane.Line, $"{lane.Base} = {lane.Read(module)}; {lane.Speed} = float4(0.0, 0.0, 0.0, 0.0);");
            Line(lanes.Fields[0].Line, "}");
        }

        for (int k = 0; k < lanes.Letters.Count; k++)
        {
            Lane lane = lanes.Letters[k];
            LetterStep each = lane.Letters!;
            Line(lane.Line, $"{Letters}.LetterDrive* {lane.Letter} = &at<{Letters}.Letters>(self)->drives[{k}];");
            uint span = each.Span is { } name ? RichEffects.NameHash(name) : 0;
            Line(lane.Line, $"{Letters}.letterEffect({lane.Letter}, 0x{RichEffects.NameHash(each.Effect):X8}u /*{each.Effect}*/, {span}u, {each.Stagger});");
            for (int a = 0; a < each.Arguments.Count; a++)
            {
                (string? named, string value) = each.Arguments[a];
                Line(lane.Line, named is null ? $"{Letters}.letterArgument({lane.Letter}, {a}u, {value});"
                    : $"{Letters}.letterArgumentNamed({lane.Letter}, 0x{RichEffects.NameHash(named):X8}u, {value});");
            }
        }
    }

    /// <summary>One step of an <c>on</c>: a base moved, a value thrown off it for a moment, or a statement as written.</summary>
    private void Happen(ReactionLanes lanes, ReactionStep step)
    {
        if (step is StatementStep statement)
        {
            Line(step.Line, statement.Text);
            return;
        }

        Lane lane = lanes.Of(step);
        if (step is LetterStep each)
        {
            Line(step.Line, $"{lane.Letter}->{(each.Flash ? "value" : "base")} = 1.0;");
            return;
        }

        var drive = (DriveStep)step;
        (string component, string field) = Lane.Split(module, drive.Target);
        if (drive.Flash)
        {
            Line(step.Line, $"at<{component}>(self)->{field} {drive.Op} {drive.Value};");
            Line(step.Line, $"{lane.Speed} = float4(0.0, 0.0, 0.0, 0.0);");
            return;
        }

        // Worked out in the field's own type, so '= 1' is 1.0 of a float.
        string from = drive.Op == "=" ? "" : $" {React}.narrow(_v.{field}, {lane.Base});";
        Line(step.Line, $"{{ {component} _v = get<{component}>(self);{from} _v.{field} {drive.Op} {drive.Value};");
        Line(step.Line, $"{lane.Base} = {React}.wide(_v.{field}); }}");
        if (drive.Motion is null && lane.Motions.Count > 0)
            Line(step.Line, $"{lane.Write(module, lane.Base)} {lane.Speed} = float4(0.0, 0.0, 0.0, 0.0);");
    }

    /// <summary>Each value to where the last block that holds wants it, or back to its base.</summary>
    private void Move(Reactive one, ReactionLanes lanes)
    {
        foreach (Lane lane in lanes.All)
            Line(lane.Line, $"float4 {lane.Goal} = {(lane.Letters is null ? lane.Base : $"{React}.wide({lane.Base})")}; uint {lane.Motion} = {(lane.Motions.Count > 0 ? 1 : 0)}u;");
        foreach (ReactionBlock block in one.Blocks.Where(b => b.Kind != "on"))
        {
            Line(block.Line, block.Kind == "always" ? "{" : $"if ({Condition(block.Header!)}) {{");
            foreach (ReactionStep step in block.Steps)
                Aim(lanes.Of(step), step);
            Line(block.Line, "}");
        }

        foreach (Lane lane in lanes.All)
        {
            if (lane.Motions.Count == 0)
            {
                Line(lane.Line, lane.Write(module, lane.Goal));
                continue;
            }

            string speed = lane.Letters is null ? lane.Speed : $"{React}.wide({lane.Speed})";
            Line(lane.Line, $"{{ {React}.Drive _d = {{ {lane.Read(module)}, {speed}, {lane.Goal}, dt }}; switch ({lane.Motion}) {{");
            for (int m = 0; m < lane.Motions.Count; m++)
                Line(lane.Line, $"case {m + 1}u: {Called(lane.Motions[m])}; break;");
            Line(lane.Line, $"default: _d.value = _d.target; _d.speed = float4(0.0, 0.0, 0.0, 0.0); break; }}");
            Line(lane.Line, $"{lane.Write(module, "_d.value")} {(lane.Letters is null ? $"{lane.Speed} = _d.speed;" : $"{lane.Speed} = _d.speed.x;")} }}");
        }
    }

    private void Aim(Lane lane, ReactionStep step)
    {
        string? motion = (step as DriveStep)?.Motion ?? (step as LetterStep)?.Motion;
        string by = $"{lane.Motion} = {(motion is null ? 0 : lane.Motions.IndexOf(motion) + 1)}u;";
        if (step is not DriveStep drive)
        {
            Line(step.Line, $"{lane.Goal} = {React}.wide(1.0); {by}");
            return;
        }

        (string component, string field) = Lane.Split(module, drive.Target);
        Line(step.Line, $"{{ {component} _v = get<{component}>(self); _v.{field} = {drive.Value};");
        Line(step.Line, $"{lane.Goal} = {React}.wide(_v.{field}); }} {by}");
    }

    /// <summary>A condition that is only a function's name is asked of the entity: <c>ui.hovered</c>, and not <c>Game.locked</c>.</summary>
    private string Condition(string written)
    {
        string[] names = written.Split('.');
        bool function = Name().IsMatch(written) && names.Length == (module.Aliases.ContainsKey(names[0]) ? 2 : 1) && written is not ("true" or "false");
        return function && !singletons.Contains(written) ? $"{written}(self)" : written;
    }

    /// <summary>A motion called on <c>_d</c>; <c>spring</c> and <c>ease</c> need no <c>using</c>.</summary>
    private string Called(string motion)
    {
        int open = motion.IndexOf('(');
        string name = open < 0 ? motion : motion[..open].Trim(), rest = open < 0 ? ")" : motion[(open + 1)..];
        if (name is "spring" or "ease" && !_own.Contains(name))
            name = $"{React}.{name}";
        return $"{name}(_d{(rest.Trim() == ")" ? "" : ", ")}{rest}";
    }

    /// <summary>Text made for <paramref name="line"/>; what it holds of further lines was written on those.</summary>
    private void Line(int line, string text)
    {
        foreach (string part in text.Split('\n'))
            _lines.Add((line++, part));
    }

    [GeneratedRegex(@"^[A-Za-z_]\w*(\.[A-Za-z_]\w*)*$")]
    private static partial Regex Name();

    [GeneratedRegex(@"\bEmit\s*\(\s*([\w.]+)\s*\(")]
    private static partial Regex Emitted();
}
