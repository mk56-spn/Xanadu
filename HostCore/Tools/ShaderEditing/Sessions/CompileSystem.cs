using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every session's compile, off the frame so typing never waits on Slang: once typing pauses (<see cref="Settle"/>),
/// or at once when asked (<see cref="CompileNow"/>), the editor's texts go to a task with their warnings read beside
/// it; when it finishes, the build goes to the preview, its problems onto their texts, and the bar says how it went
/// (<see cref="CompileStatus"/>). While a handle on the preview is held, the drag runs its own compile and only its
/// values change (<see cref="DragPreview"/>).
/// </summary>
internal sealed class CompileSystem : QuerySystem<SessionEditor, CompileState>
{
    /// <summary>How long typing has to pause before a compile starts. A text just loaded wasn't typed: its first starts at once.</summary>
    private const float Settle = 0.3f;

    /// <summary>
    /// How long a compile of code that was changed since goes on before the newer one takes its place. Shorter ones are
    /// let finish, so typing on shows something now and then.
    /// </summary>
    private static readonly TimeSpan Overtaken = TimeSpan.FromSeconds(2);

    /// <summary>Whether <paramref name="session"/>'s code is being compiled now, on another thread.</summary>
    public static bool Compiling(Entity session) => session.TryGetComponent(out CompileState state) && state.Running is { IsCompleted: false };

    public CompileSystem() => Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>());

    protected override void OnUpdate()
    {
        // A finished compile makes the plan's entities and the preview's parts, structural changes: the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
        {
            if (session.GetComponent<SessionEditor>().Code is { } code)
                Step(session, code);
        }
    }

    private void Step(Entity session, ShaderCodeEditor code)
    {
        ref CompileState state = ref session.GetComponent<CompileState>();
        state.SinceEdit = code.Edited ? 0 : state.SinceEdit + Tick.deltaTime;
        if (state.Running is { IsCompleted: true } done)
        {
            (state.Running, state.Progress, state.Stalls) = (null, null, 0);
            Finish(session, code, done.Result);
        }
        else if (state is { Running: not null, Progress: { } progress } && progress.Still > CompileLimits.StuckAfter)
        {
            progress.Cancel();
            (state.Running, state.Progress) = (null, null);
            if (state.Stalls++ >= CompileState.Retries)
            {
                string stuck = $"{code.View.Label}(1): error: the compile got stuck at \"{progress.Doing}\" and was given up. An edit, or Reset, tries again.";
                Finish(session, code, new CompileResult(state.RunningVersion, "", [], null, stuck, (long)progress.Taken.TotalMilliseconds, 0, Task.FromResult<List<SlangProblem>>([])));
            }
            else
                session.AddTag<CompileNow>();
        }
        else if (state.Held is { } held && !session.Tags.Has<HoldsProgram>())
        {
            state.Held = null;
            if (held.Version == code.Version) // Otherwise the next compile shows it all afresh.
                Finish(session, code, held);
        }
        else if (state.Unlinted is { Compiled: { Lint.IsCompleted: true } compiled } shown)
        {
            state.Unlinted = null;
            if (compiled.Version == code.Version) // Otherwise the next compile says it all afresh.
                Say(session, code, shown);
        }

        // From here on the session's tags and components change only at the end, so the state is read once.
        state = ref session.GetComponent<CompileState>();
        bool requested = session.Tags.Has<CompileNow>();
        bool now = requested | Feed(ref state, session, code.View) | code.Drag.TakeReleased();
        bool started = false;
        int version = code.Version;
        if (state.Running is not null && state.RunningVersion != version && state.SinceEdit >= Settle && state.Progress!.Taken > Overtaken)
        {
            // Its task goes on to the next place it can stop; nobody looks at what it came to.
            state.Progress.Cancel();
            (state.Running, state.Progress, state.Stalls) = (null, null, 0);
        }
        if (code.Drag.Holds)
            code.Drag.Show();
        else if (state.Running is null && (now || state.CompiledVersion != version))
        {
            if (now || state.Loading || state.SinceEdit >= Settle)
            {
                state.Stalls = state.GaveUp || state.RunningVersion != version ? 0 : state.Stalls;
                state.Progress = new CompileProgress();
                state.RunningVersion = version;
                state.Running = Run(code.CompileInputs(), state.Progress);
                started = true;
            }
        }
        else if (state.Running is null && state.EverCompiled)
            code.Drag.Warm(version);

        // A spinner over the preview until the text now loaded has had its first compile, good or bad.
        state.Loading &= state.CompiledVersion != version;
        code.PreviewSlot.Busy(state.Loading);
        bool first = !state.EverCompiled;

        if (started && first)
            session.AddComponent(new CompileStatus("compiling…", UiRole.TextMuted));
        if (started && requested)
            session.RemoveTag<CompileNow>();
        else if (!started && now && !requested)
            session.AddTag<CompileNow>();
    }

    /// <summary>Gives the preview the plan's watches and the fixture picked when they changed; true when it has to compile again for them.</summary>
    private static bool Feed(ref CompileState state, Entity session, IEditorPreview view)
    {
        bool again = false;
        StackPlan plan = session.GetComponent<SessionPlan>().Plan;
        StackFixtures fixtures = session.GetComponent<Fixtures>().Value;
        if (plan.WatchVersion != state.WatchedVersion)
        {
            state.WatchedVersion = plan.WatchVersion;
            view.UseWatches(plan.WatchedBuffers, plan.WatchedImage);
            again = true;
        }
        if (fixtures.Version != state.FixtureVersion)
        {
            state.FixtureVersion = fixtures.Version;
            view.UseFixture(fixtures.Requested);
            again = true;
        }

        return again;
    }

    /// <summary>Compiles off the frame; a stack is composed there too, and the warnings are looked for beside it.</summary>
    private static Task<CompileResult> Run(CompileInputs inputs, CompileProgress progress)
    {
        // The type names and costs are never changed after start, so the lint can read them off the frame.
        Task<List<SlangProblem>> lint = Task.Run(() => SlangLint.Check(inputs.Joined, inputs.TypeNames, inputs.ShapeCosts));
        return Task.Run(() => progress.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            SlangShaders.ResetSlangTime();
            string source = inputs.Joined;
            try
            {
                // Composing checks the stack's shape (each entry once, the files named plainly), worded as Slang's errors are.
                if (inputs.Stack is { } stack)
                    source = ShaderStack.Compose(stack, inputs.Files);
                // The open file's shapes marked, so the GPU reports where it put them; what the marks break (or a
                // problem of the code's own, worded at its real columns) compiles unmarked.
                string marked = inputs.Stack is null ? inputs.Sited[0].Text : ShaderStack.Compose(inputs.Stack, inputs.Sited);
                PreviewBuild? build;
                try { build = (PreviewBuild?)inputs.View.Compile(marked); }
                catch (Exception) when (marked != source && !progress.Stopped) { build = (PreviewBuild?)inputs.View.Compile(source); }
                return new CompileResult(inputs.Version, source, inputs.Places, build, null, clock.ElapsedMilliseconds, SlangShaders.SlangMilliseconds, lint);
            }
            catch (Exception exception)
            {
                return new CompileResult(inputs.Version, source, inputs.Places, null, exception.Message, clock.ElapsedMilliseconds, SlangShaders.SlangMilliseconds, lint);
            }
        }));
    }

    /// <summary>A finished compile: its build to the preview, then what there is to say of it.</summary>
    private static void Finish(Entity session, ShaderCodeEditor code, CompileResult compiled)
    {
        bool holds = compiled.Error is null && session.Tags.Has<HoldsProgram>();
        ref CompileState state = ref session.GetComponent<CompileState>();
        (state.CompiledVersion, state.Held) = (compiled.Version, holds ? compiled : null);
        string? error = compiled.Error;
        code.SpreadConversions(compiled.Places, compiled.Source, SlangShaders.ColourConversionsOf(compiled.Source));
        string status = "";
        if (error is null && !holds)
        {
            try { status = code.Show(compiled.Build!, compiled.Source); }
            catch (Exception exception) { error = $"{code.View.Label}(1): error: the GPU refused it: {exception.Message}"; }
        }

        if (error is null && !holds)
        {
            code.Tuning.Use(compiled.Build!.Params);
            session.GetComponent<CompileState>().EverCompiled = true;
        }

        var shown = new CompileShown(compiled, error, status);
        session.GetComponent<CompileState>().Unlinted = compiled.Lint.IsCompleted ? null : shown;
        Say(session, code, shown);
    }

    /// <summary>A compile's problems onto their texts, with the warnings there are by now, and the bar says how it went.</summary>
    private static void Say(Entity session, ShaderCodeEditor code, CompileShown shown)
    {
        (CompileResult compiled, string? error, string status) = shown;
        code.SpreadProblems(compiled.Places, compiled.Source, error, compiled.Lint.IsCompletedSuccessfully ? compiled.Lint.Result : [], compiled.Build?.Warnings ?? []);
        code.ListProblems();
        if (error is not null)
        {
            int count = code.ShownProblems.Count(problem => problem.Severity == SlangSeverity.Error);
            session.AddComponent(new CompileStatus($"{count} problem{(count == 1 ? "" : "s")}", UiRole.Bad));
            return;
        }

        int warnings = code.ShownProblems.Count;
        string warned = warnings == 0 ? "" : $" · {warnings} warning{(warnings == 1 ? "" : "s")}";
        long ms = compiled.Ms;
        double slangMs = compiled.SlangMs;
        // Slang's own share apart from ours (wrapping, rewrites, reflection); none at all when the cache had it.
        string split = slangMs > 0 ? $" (ours {Math.Max(0, ms - (long)slangMs)} · slang {(long)slangMs})" : " (cached)";
        // The library from source is the slow path: say why it couldn't be precompiled.
        if (SlangShaders.ModuleProblem is { } unbuilt)
            split += $" · library not precompiled: {unbuilt}";
        session.AddComponent(new CompileStatus($"compiled in {ms} ms{split}{warned}{status}", warnings == 0 ? UiRole.Good : UiRole.Warn));
    }
}
