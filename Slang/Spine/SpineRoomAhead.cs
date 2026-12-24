using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The room a step needs, asked for before its first thread does anything, so that a world without it is held and the step
/// runs once there is. New entities: a thread makes its number's, then one every so many threads as the step has further on
/// (<c>_spineSpawnStart</c>). Events sent from a <c>FixedStep</c>, where a lost one would tell how long the frame was. Both need how
/// many threads the step runs and about how much each does.
/// </summary>
internal sealed partial class SpineRoomAhead(SpineIr ir)
{
    /// <summary>What a spawn or an event sent in a loop is reckoned as.</summary>
    private const int Looped = 4;

    /// <summary>The most a step's ticket can be (<see cref="SpineEvents.RoomFn"/>).</summary>
    private const int MostTickets = 4095;

    private readonly IReadOnlyDictionary<string, SpineEffects> _effects = SpineChangeEvents.Effects(ir);

    /// <summary>What a system's threads need: about how many entities each makes at most, and how many of which events it sends.</summary>
    public sealed record Needs(int Spawns, IReadOnlyList<(string Event, int Most, string Ticket)> Sends);

    public Needs Of(SpineDoll1System system) =>
        new(_effects[system.Name].Spawn ? int.Max(Count(system, Spawn()), 1) : 0, system.InStep ? [.. Sends(system)] : []);

    private IEnumerable<(string Event, int Most, string Ticket)> Sends(SpineDoll1System system)
    {
        foreach (string sent in ir.Events.Select(e => e.Name))
        {
            SpineDoll1System[] senders = [.. ir.Doll1Systems.Where(s => s.InStep && (s.EventsSent.Contains(sent) || SpineEvents.Emits(s.BodyText, sent)))];
            int rounds = senders.Select(s => s.Repeat?.Most ?? 1).DefaultIfEmpty(1).Max(), place = Array.IndexOf(senders, system);
            if (place >= 0 && 1 + SpineStepCode.MostRounds * senders.Length * rounds <= MostTickets)
                yield return (sent, int.Max(Count(system, new Regex($@"\bemit\s+{Regex.Escape(sent)}\s*\(")), 1),
                    $"1u + ((_spineFrame.phase - 1u) * {senders.Length}u + {place}u) * {rounds}u + _spineRound");
        }
    }

    /// <summary>How often a thread does what <paramref name="what"/> matches, its helpers' code included.</summary>
    private int Count(SpineDoll1System system, Regex what)
    {
        HashSet<string> seen = [];
        int count = 0;
        void Read(string text)
        {
            count += what.Count(text) * (Loop().IsMatch(text) ? Looped : 1);
            foreach (SpineHelper helper in ir.Helpers)
                if (helper.Name is { } name && helper.Records && !seen.Contains(name) && Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\s*\("))
                {
                    seen.Add(name);
                    Read(helper.Text);
                }
        }
        Read(system.BodyText);
        return count;
    }

    /// <summary>The first thing a thread that has work does.</summary>
    public static string Start(SpineDoll1System system, Needs needs, SpineNames names, SpineSlots slots)
    {
        if (needs is { Spawns: 0, Sends.Count: 0 })
            return "";
        string Lower(string expression) => SpineBodyLowerer.LowerExpression(expression, names, slots.Components, slots.BareNames, slots.Indexes);
        (string thread, string threads) = system.Domain switch
        {
            OnceDomain => ("0u", "1u"),
            EntityDomain { Where: { } filter } => ("_tid.x", SpineIndex.CountExpr(SpineIndex.Slot(slots.Indexes, filter.Name)!, filter, slots, names)),
            EntityDomain => ("_tid.x", "_spineQuery(_spineQueryAt)[2]"),
            EventDomain e => ("_tid.x", $"{SpineEvents.CountFn(e.Type)}()"),
            ChangeEventDomain change => ("_tid.x", $"{SpineEvents.CountFn(names.ChangeEvent(change).Identifier)}()"),
            RelationDomain relation => ("_tid.x", $"{SpineRelations.Count(relation.Type)}()"),
            IndexDomain { Groups: false } index => ("_tid.x", $"uint({Lower(index.Count)})"),
            IndexDomain { Groups: true } index => ("_tid.x", $"uint({Lower(index.Count)}) * {SpineDispatch.GroupSize(system.Domain).X}u"),
            GroupsDomain groups => ("_tid.x", $"uint({Lower(groups.Count)}) * {SpineDispatch.GroupSize(system.Domain).X}u"),
            _ => ("_tid.y * uint(screenSize.x) + _tid.x", "uint(screenSize.x) * uint(screenSize.y)"),
        };
        if (system.Repeat is { } repeat)
            (thread, threads) = ($"_spineRound * ({threads}) + {thread}", $"({threads}) * {repeat.Most}u");
        string events = string.Concat(needs.Sends.Select(s => $"    if (!{SpineEvents.RoomFn(s.Event)}({s.Ticket}, uint({threads}) * {s.Most}u)) return;\n"));
        return needs.Spawns == 0 ? events : $"{events}    if (!_spineSpawnStart({thread}, {threads}, {needs.Spawns}u)) return;\n";
    }

    [GeneratedRegex(@"\bspawn\b")]
    private static partial Regex Spawn();

    [GeneratedRegex(@"\b(?:for|while)\b")]
    private static partial Regex Loop();
}
