using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Spine;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// RESOURCES' rows (<c>ide.resources</c>): while a Spine world runs, its gauges (how many entities live; each cap of the
/// world, as used against what there is, in the warning colour near full and the bad one when full: a pool silently full
/// is the classic bug of a GPU-driven game, and these show it coming), then every resource of the open stack's plan with
/// its kind and size (watched ones lit), then every pass. The thing selected in the plan arrives selected.
/// </summary>
internal static class IdeResourceRows
{
    /// <summary>A cap this full or more is near it.</summary>
    private const float Near = 0.8f;

    public static IdePanelRows.Rows Of(StackPlan plan, IReadOnlyList<Entity> things, SpineWorldGauges? gauges, bool reveal, out string title)
    {
        var b = new IdeRowsBuilder(reveal);
        if (gauges is not null)
        {
            int world = b.Add($"World   {gauges.Live:N0} live", -1, "world");
            for (int i = 0; i < gauges.Caps.Count; i++)
            {
                SpineGauge cap = gauges.Caps[i];
                uint colour = cap.Share >= 1f ? IdeRowsBuilder.Colour(UiPaint.Slot.Bad) : cap.Share >= Near ? IdeRowsBuilder.Colour(UiPaint.Slot.Warn) : 0;
                b.Add($"{cap.Name}   {Short(cap.Used)} / {Short(cap.Cap)}", world, cap.Name, colour: colour, flags: colour == 0 ? IdeFileRow.Dimmed : 0);
            }
        }
        if (plan.Shown is null)
        {
            b.Add("compiling...", -1, "compiling", flags: IdeFileRow.Dimmed);
            title = "";
            return IdePanelRows.Rows.Of(b);
        }
        int resources = 0, passes = 0;
        int heading = b.Add("Resources", -1, "resources");
        for (int i = 0; i < things.Count; i++)
        {
            Entity thing = things[i];
            if (plan.ResourceOf(thing) is not { } shape)
                continue;
            resources++;
            bool watched = thing.Tags.Has<Watched>();
            uint how = (plan.CanWatch(thing) ? IdeRowAct.Watchable : 0) | (watched ? IdeRowAct.Watched : 0);
            string name = thing.GetComponent<Name>().Value;
            b.Add($"{name}   {PlanRows.Words(shape)}{(watched ? "   watched" : "")}", heading, name, new IdeRowAct(IdeRowAct.Plan, (uint)i + 1, how, 0),
                flags: thing.Tags.Has<Selected>() ? IdeFileRow.Current : 0, colour: watched ? IdeRowsBuilder.Colour(UiPaint.Slot.Accent) : 0);
        }
        heading = b.Add("Passes", -1, "passes");
        for (int i = 0; i < things.Count; i++)
        {
            Entity thing = things[i];
            if (plan.PassOf(thing) is null)
                continue;
            passes++;
            string name = thing.GetComponent<Name>().Value;
            int runs = plan.Runs(thing);
            b.Add(runs > 1 ? $"{name}   x{runs}" : name, heading, name, new IdeRowAct(IdeRowAct.Plan, (uint)i + 1, 0, 0),
                flags: thing.Tags.Has<Selected>() ? IdeFileRow.Current : 0);
        }
        title = $"{resources} resources, {passes} passes";
        return IdePanelRows.Rows.Of(b);
    }

    /// <summary>The plan's passes and resources the panels name, numbered from 1 in this order: resources, then passes.</summary>
    public static Entity[] Things(StackPlan plan)
    {
        List<Entity> things = [];
        foreach (Entity resource in plan.Resources)
            if (!StackGraph.Generated(resource.GetComponent<Name>().Value) && plan.ResourceOf(resource) is not null)
                things.Add(resource);
        foreach (Entity pass in plan.Passes)
            if (!StackGraph.Generated(pass.GetComponent<Name>().Value))
                things.Add(pass);
        return [.. things];
    }

    /// <summary>A count in at most four figures: 950, 33.0k, 1.0M, 1.6G.</summary>
    private static string Short(long n) => n switch
    {
        < 1_000 => $"{n}",
        < 1_000_000 => $"{n / 1e3:0.#}k",
        < 1_000_000_000 => $"{n / 1e6:0.#}M",
        _ => $"{n / 1e9:0.#}G",
    };
}
