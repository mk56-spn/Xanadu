using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Making a session's texts (<see cref="TextDoc"/> and the tags beside it) and reading them.</summary>
internal static class Texts
{
    /// <summary>A text of <paramref name="session"/> holding <paramref name="text"/>, named <paramref name="name"/>; its kind is the caller's tag.</summary>
    private static Entity Make(Entity session, string name, string text)
    {
        var buffer = new TextBuffer();
        buffer.Load(text);
        Entity made = session.Store.CreateEntity(new Owner(session), new Name(name), new TextDoc(buffer), new TextProblems());
        return made;
    }

    /// <summary>One of the stack's files.</summary>
    public static Entity StackFile(Entity session, StackFile file)
    {
        Entity made = Make(session, file.Name, file.Text);
        made.AddTag<StackText>();
        return made;
    }

    /// <summary>The module at <paramref name="path"/>: the stack's own file when it is one, else the library's, read-only until asked: the session's text of it, made the first time; null when the library hasn't got it.</summary>
    public static Entity Module(Entity session, string path)
    {
        if (StackFiles(session).Find(file => PathOf(file) == path) is { IsNull: false } own)
            return own;
        bool spine = SpineSources.Holds(path);
        string label = CodePlace.LabelOf(path);
        if (Find<LibraryText>(session, label) is { IsNull: false } held)
            return held;
        string? text = spine
            ? SpineSources.Read(path)
            : SlangShaders.LibraryModules().FirstOrDefault(module => module.Path == path).Text;
        if (text is null)
            return default;
        Entity made = Make(session, label, text);
        made.AddComponent(new FilePath(path));
        made.AddComponent(new SavedText(text));
        made.AddTags(Tags.Get<LibraryText, ReadOnly>());
        return made;
    }

    /// <summary>The session's text the IDE made named <paramref name="label"/>, read-only, made the first time.</summary>
    public static Entity Generated(Entity session, string label, string text)
    {
        if (Find<GeneratedText>(session, label) is { IsNull: false } held)
            return held;
        Entity made = Make(session, label, text);
        made.AddTags(Tags.Get<GeneratedText, ReadOnly>());
        return made;
    }

    /// <summary>The live templates file, editable, made the first time; null when no templates file is installed.</summary>
    public static Entity Templates(Entity session)
    {
        if (CodeTemplates.Store is not { } store)
            return default;
        string label = ShaderStacks.NameOf(store.Path);
        if (Find<TemplateText>(session, label) is { IsNull: false } held)
            return held;
        string text = store.Text();
        Entity made = Make(session, label, text);
        made.AddComponent(new SavedText(text));
        made.AddTag<TemplateText>();
        return made;
    }

    /// <summary>The file a text is of, when it is a module's: a Spine stack's files are named from the Spine's folder. Null for any other.</summary>
    public static string? PathOf(Entity text) => text.TryGetComponent(out FilePath file) ? file.Value
        : IsStack(text) && System.IO.Path.Combine(SpineSources.Root, Label(text)) is var path && System.IO.File.Exists(path) ? path : null;

    /// <summary>The session's module texts as they are being edited, by their files' paths.</summary>
    public static Dictionary<string, string> Edited(Entity session)
    {
        var edited = new Dictionary<string, string>();
        foreach (Entity text in All(session))
        {
            if ((IsStack(text) || Dirty(text)) && PathOf(text) is { } path)
                edited[path] = Buffer(text).Text;
        }

        return edited;
    }

    public static TextBuffer Buffer(Entity text) => text.GetComponent<TextDoc>().Buffer;
    public static TextHistory History(Entity text) => text.GetComponent<TextDoc>().History;
    public static string Label(Entity text) => text.GetComponent<Name>().Value;
    public static bool IsStack(Entity text) => text.Tags.Has<StackText>();
    public static bool IsReadOnly(Entity text) => text.Tags.Has<ReadOnly>();
    public static bool IsGenerated(Entity text) => text.Tags.Has<GeneratedText>();
    public static List<SlangProblem> Problems(Entity text) => text.GetComponent<TextProblems>().All;

    /// <summary>The compile's problems on the text's lines, after the checks failing now.</summary>
    public static void SetCompiled(Entity text, List<SlangProblem> compiled)
    {
        ref TextProblems problems = ref text.GetComponent<TextProblems>();
        problems.Compiled = compiled;
        problems.All = [.. problems.Firing, .. compiled];
    }

    /// <summary>The GPU checks failing now on the text's lines, before the compile's.</summary>
    public static void SetFiring(Entity text, List<SlangProblem> firing)
    {
        ref TextProblems problems = ref text.GetComponent<TextProblems>();
        problems.Firing = firing;
        problems.All = [.. firing, .. problems.Compiled];
    }

    /// <summary>Whether a module's text differs from its file; never for the others.</summary>
    public static bool Dirty(Entity text)
    {
        if (!text.TryGetComponent(out SavedText _))
            return false;
        ref SavedText saved = ref text.GetComponent<SavedText>();
        TextBuffer buffer = Buffer(text);
        if (saved.ReadVersion != buffer.Version)
        {
            saved.ReadVersion = buffer.Version;
            saved.Differs = buffer.Text != saved.Text;
        }

        return saved.Differs;
    }

    /// <summary>A module was written: what its file holds is the buffer now.</summary>
    public static void Saved(Entity text) => text.GetComponent<SavedText>() = new SavedText(Buffer(text).Text);

    /// <summary>The session's stack files, in name order.</summary>
    public static List<Entity> StackFiles(Entity session)
    {
        var files = new List<Entity>();
        foreach (EntityLink<Owner> link in session.GetIncomingLinks<Owner>())
        {
            if (link.Entity.Tags.Has<StackText>())
                files.Add(link.Entity);
        }

        files.Sort((a, b) => string.CompareOrdinal(Label(a), Label(b)));
        return files;
    }

    /// <summary>The session's text of a kind named <paramref name="name"/>; null for none.</summary>
    public static Entity Find<T>(Entity session, string name) where T : struct, ITag
    {
        foreach (Entity named in session.Store.ComponentIndex<Name, string>()[name])
        {
            if (named.Tags.Has<T>() && named.TryGetComponent(out Owner owner) && owner.Target == session)
                return named;
        }

        return default;
    }

    /// <summary>Every text the session holds.</summary>
    public static List<Entity> All(Entity session)
    {
        var all = new List<Entity>();
        foreach (EntityLink<Owner> link in session.GetIncomingLinks<Owner>())
        {
            if (link.Entity.HasComponent<TextDoc>())
                all.Add(link.Entity);
        }

        return all;
    }

    /// <summary>Deletes every text the session holds (it closes).</summary>
    public static void DeleteAll(Entity session)
    {
        foreach (Entity text in All(session))
            text.DeleteEntity();
    }
}
