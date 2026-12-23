using System.Collections.Generic;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// FIND's row and HISTORY's list (<c>ide.find</c>): carries out what they ask on the preview's search
/// (<see cref="WatchSearch"/>), and words what it found.
/// </summary>
internal sealed class WatchPanel(IdeFindLink link)
{
    /// <summary>The characters a line of the list takes before it is cut into another.</summary>
    private const int LineChars = 46;

    /// <summary>The characters up to which a change's system and event share a line.</summary>
    private const int ShortChars = 60;

    private (WatchHistory? List, int Rows, int? Reach, string? Progress, long First) _shown;

    /// <summary>
    /// Whether <paramref name="request"/> would move the run or change its world while a search has it: it only gives the
    /// search up, so the tape stays whole.
    /// </summary>
    public static bool Stops(IdeRequest request, SpinePreview? spine)
    {
        if (spine is not { Search: { Busy: true } search } || !Moves(request.Verb))
            return false;
        search.Cancel();
        return true;
    }

    private static bool Moves(uint verb) => verb is >= IdeRequest.Toggle and <= IdeRequest.Fixture or IdeRequest.Hold or IdeRequest.Undo or IdeRequest.Redo
        or IdeRequest.Delete or IdeRequest.Duplicate or >= IdeRequest.RunTo and <= IdeRequest.SetField;

    /// <summary>Carries out an ask of FIND's or HISTORY's; false for any other.</summary>
    public bool Request(IdeRequest request, SpinePreview? spine, EntityPanel entity, SingletonRows values)
    {
        if (request.Verb is < IdeRequest.FindBack or > IdeRequest.CloseHistory)
            return false;
        if (spine is not { Plan: { } plan, Search: { } search })
            return true;
        switch (request.Verb)
        {
            case IdeRequest.BreakWhen when search.Armed is not null:
                search.Arm(null);
                break;
            case IdeRequest.FindBack or IdeRequest.FindOn or IdeRequest.BreakWhen:
                (WatchCondition? condition, string? problem) = WatchCondition.Of(plan, link.Condition, Picked(spine));
                if (condition is null)
                    search.Say(problem!);
                else if (request.Verb == IdeRequest.BreakWhen)
                    search.Arm(condition);
                else
                    search.Find(condition, back: request.Verb == IdeRequest.FindBack);
                break;
            case IdeRequest.StopFinding:
                search.Cancel();
                break;
            case IdeRequest.ShowHistory:
                string? name = spine.Inspection.Entity > 0 && request.Key < Singleton ? entity.FieldName(request.Key) : values.FieldName(request.Key & ~Singleton);
                if (name is null)
                    break;
                (WatchedValue? value, string? wrong) = WatchedValue.Of(plan, name, Picked(spine));
                if (value is null)
                    search.Say(wrong!);
                else
                    search.ListChanges(value);
                break;
            case IdeRequest.OpenChange when request.Key > 0:
                search.GoTo((int)request.Key - 1);
                break;
            case IdeRequest.OlderChanges:
                search.ListOlder();
                break;
            case IdeRequest.CloseHistory:
                search.CloseHistory();
                break;
        }
        return true;
    }

    /// <summary>Added to a field's number when it is the picked singleton's, not the picked entity's (<c>ide.inspect</c>).</summary>
    private const uint Singleton = 0x80000000;

    private static (uint Id, uint Revision)? Picked(SpinePreview spine) =>
        spine.Inspection is { Entity: > 0, Picked: { } picked } inspection ? (inspection.Entity - 1, picked.Revision) : null;

    /// <summary>Once a frame: what the row says and the list, made again when it grew.</summary>
    public void Show(SpinePreview? spine)
    {
        if (spine is not { Plan: { } plan, Search: { } search } || !SpineWatch.In(plan))
        {
            link.Show("", 0);
            return;
        }
        (string text, bool good) = search.Message;
        link.Show(search.Progress ?? text, IdeFindLink.Usable | (search.Busy ? IdeFindLink.Busy : 0) | (search.Armed is not null ? IdeFindLink.Armed : 0)
            | (good || search.Busy ? 0 : IdeFindLink.Bad) | (search.History is not null ? IdeFindLink.History : 0) | (search.History is { More: true } ? IdeFindLink.More : 0));
        WatchHistory? list = search.History;
        // Frame numbers count from the run's start, which a replay puts back: the first frame's says when they moved.
        var now = (list, list?.Rows.Count ?? 0, list?.Reach, search.Progress, search.Shown(0));
        if (now == _shown)
            return;
        _shown = now;
        link.Lines.Show(list is null ? "" : Head(list, search), list is null ? [] : Lines(plan, list, search));
    }

    /// <summary>What is listed, and how far back it reaches.</summary>
    private static string Head(WatchHistory list, WatchSearch search)
    {
        string title = $"{list.Value.Name}: {list.Rows.Count} change{(list.Rows.Count == 1 ? "" : "s")}{(list.Until is { } until ? $" before frame {search.Shown(until.Frame)}" : "")}";
        return list.Reach is not { } reach ? $"{title}, looking"
            : $"{title}, back to frame {search.Shown(reach)}{(search.Busy ? ", looking on" : list.More ? ", OLDER goes on" : reach == 0 ? ", the run's start" : ", the oldest kept")}";
    }

    private static List<IdeLine> Lines(SpinePlan plan, WatchHistory list, WatchSearch search)
    {
        List<IdeLine> lines = [];
        uint dim = IdeRowsBuilder.Colour(UiPaint.Slot.TextDim), warn = IdeRowsBuilder.Colour(UiPaint.Slot.Warn);
        foreach (string line in list.Differs is { } differs ? IdeFindLink.Wrapped($"Not the run's own: {differs}.", LineChars) : [])
            lines.Add(IdeLine.Of("", line, colour: warn));
        for (int i = 0; i < list.Rows.Count; i++)
        {
            SpineWatchRow row = list.Rows[i];
            uint key = (uint)i + 1;
            lines.Add(IdeLine.Of($"frame {search.Shown(row.At.Frame)}", $"{WatchWords.Change(list.Value.Target, row)}   {search.Seconds(row.At.Frame):0.00} s", key, IdeLine.Clicks));
            string writer = WatchWords.Writer(plan, row.At), happened = WatchWords.Event(plan, row);
            foreach (string line in (string[])(writer.Length + happened.Length <= ShortChars ? [$"{writer}, {happened}"] : [writer, happened]))
                lines.Add(IdeLine.Of("", line, key, IdeLine.Clicks, dim));
        }
        return lines;
    }
}
