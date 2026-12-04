using System.Collections.Generic;
using System.Globalization;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Local history in the editor: a copy a save kept of one of the stack's files (<see cref="IShaderStackStore.Versions"/>)
/// shown read-only in the other view, beside the file as it is now, its lines that differ marked on both sides
/// (<see cref="HistoryMarks"/>). The question over it restores the copy into the file's buffer as one undoable edit;
/// nothing is written until the stack is saved.
/// </summary>
internal static class LocalHistory
{
    /// <summary>How a copy is named in its tab and in the list: the file, then when it was saved (local time).</summary>
    public static string When(FileVersion version) =>
        version.Saved.ToLocalTime().ToString("d MMM HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>The copies saves kept of <paramref name="file"/> in <paramref name="stack"/>, newest first, each with how far it is from the file now; picking one shows it.</summary>
    public static List<PickItem> Items(ShaderCodeEditor code, string stack, Entity file)
    {
        TextBuffer now = Texts.Buffer(file);
        var items = new List<PickItem>();
        foreach (FileVersion version in ShaderStacks.Store.Versions(stack, Texts.Label(file)))
        {
            string? old = ShaderStacks.Store.ReadVersion(version);
            LineDiff diff = LineDiff.Of(old?.Split('\n') ?? [], now.Lines);
            string detail = old is null ? "gone" : diff.Added + diff.Removed == 0 ? "same as now" : $"−{diff.Removed} +{diff.Added} lines";
            items.Add(new PickItem(When(version), detail, "version", () => Show(code, file, version)));
        }

        return items.Count > 0 ? items : [new PickItem("No saves kept yet", "each Ctrl+S keeps a copy", "", () => { })];
    }

    /// <summary>Shows <paramref name="version"/> of <paramref name="current"/> in the other view (split off when there is one view); false when its copy is gone.</summary>
    public static bool Show(ShaderCodeEditor code, Entity current, FileVersion version)
    {
        if (ShaderStacks.Store.ReadVersion(version) is not { } old)
            return false;
        Entity session = code.Session;
        Entity made = Texts.Generated(session, $"{version.File} @ {When(version)}", old);
        made.AddComponent(new ComparedWith(current));
        TextBuffer now = Texts.Buffer(current);
        made.AddComponent(new LineChanges(LineDiff.Of(Texts.Buffer(made).Lines, now.Lines), now.Version));

        EditorGroup here = CodeViews.Selected(session);
        if (CodeViews.Of(session).Count < CodeViews.Most)
            CodeViews.Split(code);
        EditorGroup beside = CodeViews.Of(session).Find(view => view != here) ?? here;
        beside.OpenFile(made);
        CodeViews.Select(here);
        here.Focus();
        LineDiff diff = made.GetComponent<LineChanges>().Diff;
        beside.Ask(new EditorQuestion(
            $"Restore {version.File} as saved {When(version)}?",
            $"{diff.Removed} lines here, {diff.Added} in the file now differ (marked). Ctrl+Z in the file undoes it.", "RESTORE",
            () => Restore(current, old)));
        return true;
    }

    /// <summary>Puts <paramref name="text"/> into the file's buffer as one step of its undo, the caret kept on its line.</summary>
    public static void Restore(Entity current, string text)
    {
        TextBuffer buffer = Texts.Buffer(current);
        if (buffer.Text == text)
            return;
        int line = buffer.Line;
        TextHistory history = Texts.History(current);
        history.Hold();
        buffer.SelectAll();
        buffer.Insert(text);
        buffer.Place(line, 0);
        history.LetGo();
    }
}

/// <summary>
/// Marks a view's lines that local history found different: on an older copy, the lines gone (red) or changed (amber)
/// since; on the file it is compared with, the lines new (green) or changed. Worked out again when the file changes.
/// </summary>
internal sealed class HistoryMarks(EntityStore store)
{
    private static readonly Color Gone = UiRole.Bad;
    private static readonly Color New = UiRole.Good;
    private static readonly Color Changed = UiRole.Warn;
    private const float TintStrength = 0.16f;

    private readonly ArchetypeQuery<TextDoc, ComparedWith, LineChanges> _compared = store.Query<TextDoc, ComparedWith, LineChanges>();

    /// <summary>What the marks on <paramref name="buffer"/> depend on, so the view redraws when they move.</summary>
    public int Version(TextBuffer buffer) => _compared.Each(new Versions(buffer)).Hash;

    /// <summary>Marks one line, unless something (a problem) already did.</summary>
    public void Decorate(TextBuffer buffer, int line, TextLineDecor decor)
    {
        if (decor.Mark is not null)
            return;
        LineChange? change = _compared.Each(new Find(buffer, line)).Change;
        if (change is { } found)
        {
            Color colour = found switch { LineChange.Removed => Gone, LineChange.Added => New, _ => Changed };
            decor.Mark = new TextLineMark(UiPaint.Faded(colour, TintStrength), colour);
        }
    }

    /// <summary>Every comparison touching the buffer: its diff made again when the newer text moved on.</summary>
    private struct Find(TextBuffer buffer, int line) : IEach<TextDoc, ComparedWith, LineChanges>
    {
        public LineChange? Change;

        public void Execute(ref TextDoc doc, ref ComparedWith compared, ref LineChanges changes)
        {
            if (compared.Target.IsNull || !compared.Target.HasComponent<TextDoc>())
                return;
            TextBuffer now = compared.Target.GetComponent<TextDoc>().Buffer;
            if (doc.Buffer != buffer && now != buffer)
                return;
            if (changes.Version != now.Version)
                changes = new LineChanges(LineDiff.Of(doc.Buffer.Lines, now.Lines), now.Version);
            IReadOnlyDictionary<int, LineChange> side = doc.Buffer == buffer ? changes.Diff.Old : changes.Diff.New;
            if (side.TryGetValue(line, out LineChange change))
                Change = change;
        }
    }

    private struct Versions(TextBuffer buffer) : IEach<TextDoc, ComparedWith, LineChanges>
    {
        public int Hash;

        public void Execute(ref TextDoc doc, ref ComparedWith compared, ref LineChanges changes)
        {
            if (compared.Target.IsNull || !compared.Target.HasComponent<TextDoc>())
                return;
            TextBuffer now = compared.Target.GetComponent<TextDoc>().Buffer;
            if (doc.Buffer == buffer || now == buffer)
                Hash = HashCode.Combine(Hash, now.Version, doc.Buffer.GetHashCode());
        }
    }
}
