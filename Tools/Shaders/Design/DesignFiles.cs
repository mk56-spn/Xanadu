using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;
using Xanadu.Ui.Editing;
using XSlang;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>What the open files' texts are to the scenes edited in the UI section, since they were last looked at.</summary>
internal enum DesignTexts
{
    /// <summary>As they were, or as the section wrote them.</summary>
    Same,

    /// <summary>Something else changed the code around the scenes, which say what they did.</summary>
    Around,

    /// <summary>Something else changed values in the scenes: they have those now, and what was edited since. The game hasn't until it starts again.</summary>
    Values,

    /// <summary>They have other scenes, or were just opened: the document starts from them.</summary>
    New,
}

/// <summary>
/// The open stack's files as the UI section edits them: a <see cref="SceneDocument"/> on their scenes, and the texts it is
/// written into, off the frame (<see cref="Write"/>) or at once when the files are about to be left (<see cref="Flush"/>).
/// </summary>
internal sealed class DesignFiles
{
    private readonly Dictionary<string, (Entity Text, int Version)> _texts = [];
    private Task<SceneLowered[]>? _running;

    /// <summary>The scenes; null when no file is read.</summary>
    public SceneDocument? Document { get; private set; }

    /// <summary>Why a file doesn't read; null when all do. Its scenes are left out, or as they last read.</summary>
    public string? Problem { get; private set; }

    /// <summary>What was edited here and not written yet when a text was changed by hand under it; for the note, once.</summary>
    private string? _parted;

    /// <summary>The texts' versions when they were last looked at.</summary>
    private int _looked;

    public bool Writing => _running is not null;

    /// <summary>The files that were read, in the stack's order.</summary>
    public IEnumerable<string> Names => _texts.Keys;

    public Entity Text(string file) => _texts[file].Text;

    public void Forget()
    {
        _texts.Clear();
        (Document, Problem, _parted, _running) = (null, null, null, null);
    }

    /// <summary>Looks at the texts again when one changed.</summary>
    public DesignTexts Read(Entity session)
    {
        List<Entity> files = [.. Texts.StackFiles(session).Where(f => !Texts.IsReadOnly(f))];
        var looked = new HashCode();
        foreach (Entity file in files)
        {
            looked.Add(file.Id);
            looked.Add(Texts.Buffer(file).Version);
        }
        if (Document is not null && looked.ToHashCode() == _looked)
            return DesignTexts.Same;
        _looked = looked.ToHashCode();
        if (Document is { } held && files.Select(Texts.Label).SequenceEqual(_texts.Keys)
            && files.Where(f => _texts[Texts.Label(f)] != (f, Texts.Buffer(f).Version)).ToList() is var changed)
        {
            List<LiveScene> before = [.. changed.SelectMany(f => held.Scenes(Texts.Label(f)))];
            if (changed.All(f => Takes(held, f)))
            {
                Problem = null;
                return changed.Count == 0 ? DesignTexts.Same
                    : before.Zip(changed.SelectMany(f => held.Scenes(Texts.Label(f)))).All(p => p.First.Says(p.Second)) ? DesignTexts.Around : DesignTexts.Values;
            }
        }

        Problem = files.Select(f => Unread(Texts.Buffer(f).Text)).FirstOrDefault(p => p is not null);
        if (Problem is not null && Document is not null)
            return DesignTexts.Same; // The scenes, and what was edited in them, stay until it reads.
        files.RemoveAll(f => Unread(Texts.Buffer(f).Text) is not null);
        if (Document is not null)
            PutUnder(files);
        _texts.Clear();
        foreach (Entity file in files)
            _texts[Texts.Label(file)] = (file, Texts.Buffer(file).Version);
        (Document, _running) = (new SceneDocument(files.Select(f => (Texts.Label(f), Texts.Buffer(f).Text))), null);
        return DesignTexts.New;
    }

    /// <summary>Why a text doesn't read; null when it does.</summary>
    private static string? Unread(string text)
    {
        try
        {
            LiveScene.Read(text);
            return null;
        }
        catch (XsError problem)
        {
            return problem.Message;
        }
    }

    private bool Takes(SceneDocument document, Entity file)
    {
        (string name, string text) = (Texts.Label(file), Texts.Buffer(file).Text);
        SceneStep now = document.Now(name);
        if (now.Lowered?.Text == text)
            document.WrittenIs(now);
        else if (document.Written(name).Text != text && !document.TextIs(name, text))
            return false;
        _texts[name] = (file, Texts.Buffer(file).Version);
        return true;
    }

    /// <summary>
    /// The texts have other scenes than what was edited here and isn't written yet, which can't be done to them. It isn't
    /// lost: it goes into each text's history as the step before the text that is there.
    /// </summary>
    private void PutUnder(List<Entity> files)
    {
        foreach (string name in Document!.Unwritten.ToList())
        {
            if (files.Find(f => Texts.Label(f) == name) is not { IsNull: false } file || Document.Lowering(name)() is not { Text: { } edited })
                continue;
            string text = Texts.Buffer(file).Text;
            Put(file, edited.Text);
            if (text == edited.Text)
                continue;
            Put(file, text);
            _parted = "The code changed under the unsaved edits: undo brings them back";
        }
    }

    public string? TakeParted()
    {
        string? parted = _parted;
        _parted = null;
        return parted;
    }

    /// <summary>Starts writing the scenes as they are now, on another thread. Nothing when that runs already, or they are written out.</summary>
    public void Write()
    {
        if (_running is not null || Document is not { } document)
            return;
        Func<SceneLowered>[] work = [.. document.Unwritten.Select(file => Lowering(document, file))];
        _running = Task.Run(() => work.Select(w => w()).ToArray());
    }

    /// <summary>A file's scenes written, whatever goes wrong: what can't be is said, and the document still has it.</summary>
    private static Func<SceneLowered> Lowering(SceneDocument document, string file)
    {
        SceneStep now = document.Now(file);
        Func<SceneLowered> lowering = document.Lowering(file);
        return () =>
        {
            try
            {
                return lowering();
            }
            catch (Exception e)
            {
                return new SceneLowered(now, null, e.Message);
            }
        };
    }

    /// <summary>What <see cref="Write"/> came to, once it is done; null until then. What was edited meanwhile isn't in it.</summary>
    public SceneLowered[]? TakeWritten()
    {
        if (_running is not { IsCompleted: true } done)
            return null;
        _running = null;
        foreach (SceneLowered lowered in done.Result)
            if (lowered.Text is not null)
                Document!.Keep(lowered);
        return done.Result;
    }

    /// <summary>Puts written scenes into their files' texts, one undo step each.</summary>
    public void Take(IEnumerable<SceneLowered> written)
    {
        foreach (SceneLowered lowered in written)
        {
            if (lowered.Text is not { } text)
                continue;
            (Entity file, _) = _texts[lowered.Step.File];
            Put(file, text.Text);
            _texts[lowered.Step.File] = (file, Texts.Buffer(file).Version);
            Document!.WrittenIs(lowered.Step);
        }
    }

    /// <summary>Writes everything edited into the texts now, for files about to be left; why some couldn't be, or null.</summary>
    public string? Flush()
    {
        _running = null;
        if (Document is null)
            return null;
        SceneLowered[] written = [.. Document.Unwritten.ToList().Select(f => Lowering(Document, f)())];
        foreach (SceneLowered lowered in written.Where(l => l.Text is not null))
            Document.Keep(lowered);
        Take(written);
        return written.FirstOrDefault(l => l.Problem is not null)?.Problem;
    }

    /// <summary>The scenes as the texts spawn them: each one's shape, and the keys of its entities by number.</summary>
    public IEnumerable<(string Name, uint Shape, IReadOnlyList<uint> Keys)> Spawned() =>
        Names.SelectMany(f => FrameParser.ParseFile(f, Document!.Written(f).Text, []).Items.OfType<SceneBlockItem>()
            .Select(s => (s.Name, s.Shape, Document.Written(f).Keys[s.Name])));

    /// <summary>The line of an entity in its file's text, or of its scene; null when it has none there.</summary>
    public int? LineOf(string file, string scene, uint key)
    {
        if (Document is null || !_texts.ContainsKey(file)
            || FrameParser.ParseFile(file, Document.Written(file).Text, []).Items.OfType<SceneBlockItem>().FirstOrDefault(s => s.Name == scene) is not { } block)
            return null;
        return key == SceneChange.None ? block.Line : block.Nodes.ElementAtOrDefault(Document.Written(file).Keys[scene].ToList().IndexOf(key))?.Line;
    }

    /// <summary>Goes a step back or on in the texts' own history, when the document has none left; whether there was one.</summary>
    public bool StepText(bool undo)
    {
        if (Document is not { } document)
            return false;
        foreach ((string name, (Entity text, _)) in _texts)
        {
            TextHistory history = Texts.History(text);
            string shown = document.Now(name).Lowered?.Text ?? "";
            int steps = 0;
            // Saves are steps of the text too: past those the document already went back over.
            while (undo && Texts.Buffer(text).Text != shown && history.Undo())
                steps++;
            if (Texts.Buffer(text).Text == shown && (undo ? history.Undo() : history.Redo()))
                return true;
            for (; steps > 0; steps--)
                history.Redo();
        }

        return false;
    }

    /// <summary>Puts <paramref name="text"/> in where it differs, as one undo step.</summary>
    private static void Put(Entity file, string text)
    {
        TextBuffer buffer = Texts.Buffer(file);
        if (buffer.Text == text)
            return;
        TextHistory history = Texts.History(file);
        string[] lines = text.Split('\n');
        int most = Math.Min(lines.Length, buffer.Lines.Count), from = 0, tail = 0;
        while (from < most - 1 && buffer.Lines[from] == lines[from])
            from++;
        while (tail < most - from - 1 && buffer.Lines[^(tail + 1)] == lines[^(tail + 1)])
            tail++;
        // What was typed before is a step of its own.
        history.After(typing: false, 0f);
        buffer.Place(from, 0);
        int last = buffer.Lines.Count - 1 - tail;
        buffer.Place(last, buffer.Lines[last].Length, extend: true);
        buffer.Insert(string.Join('\n', lines[from..^tail]));
        buffer.Place(from, 0);
        history.After(typing: false, 0f);
    }
}
