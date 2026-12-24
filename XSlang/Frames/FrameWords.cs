using System;
using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// A frame's words (Docs/xslang/frame-lists.md §8.4): one for each test and for each call that returns something. A word
/// is read and written by the name of its step, whose place is a number the program is given (<see cref="Numbers"/>), so
/// an engine list's steps are the same code whatever else a game's lists test.
/// </summary>
public sealed class FrameWords
{
    /// <summary>The frame's words: a buffer of the program's own.</summary>
    public const string Buffer = "_spineFrameWords";

    /// <summary>What a test's word is while the branch it stands in is closed: no branch of its own is open.</summary>
    private const string Closed = "0xFFFFFFFFu";

    /// <summary>The branch of a test that stands in none.</summary>
    private const uint Always = 0xFFFFFFFEu;

    private readonly Dictionary<FlatTest, (int At, string Step)> _tests = [];
    private readonly Dictionary<FlatCall, (int At, string Step)> _results = [];
    private readonly Dictionary<FlatCall, string> _steps = [];
    private readonly HashSet<FlatTest> _gated = [];
    private readonly List<FrameNumber> _numbers = [];

    internal FrameWords(IReadOnlyList<FlatRow> rows)
    {
        Dictionary<string, int> named = new(StringComparer.Ordinal);
        string Next(string name) => $"{name}{named[name] = named.GetValueOrDefault(name, -1) + 1}";
        foreach (FlatStep step in rows.SelectMany(r => r.Steps))
        {
            if (step is FlatTest test)
                _tests[test] = (Count, Next($"_spineTest_{test.List.Module.Name.Replace('.', '_')}_{test.List.Name}_"));
            else if (step is FlatCall call)
            {
                // The engine's by module too: two of its modules may name a step the same, and which of them a game has must not tell in either.
                _steps[call] = Next(EngineModules.Has(call.System.Module.Name) ? $"{call.System.Name}__{call.System.Module.Name.Replace('.', '_')}_" : $"{call.System.Name}__");
                if (call.System.Item.Return != "void")
                    _results[call] = (Count, _steps[call]);
                if (call.Gate is { } gate)
                    _gated.Add(gate.Test);
            }
        }

        foreach ((int at, string step) in _tests.Values.Concat(_results.Values))
            _numbers.Add(new FrameNumber(At(step), step, (uint)at));
        foreach ((FlatTest test, (_, string step)) in _tests)
        {
            _numbers.Add(new FrameNumber(OuterWord(step), step, test.Gate is { } outer ? (uint)_tests[outer.Test].At : 0u));
            _numbers.Add(new FrameNumber(OuterOpen(step), step, test.Gate?.Open ?? Always));
        }
    }

    public int Count => _tests.Count + _results.Count;

    /// <summary>Every number the steps' code names, and what it is in this program.</summary>
    public IReadOnlyList<FrameNumber> Numbers => _numbers;

    public bool Returns(FlatCall call) => _results.ContainsKey(call);

    /// <summary>The step a call or a test is.</summary>
    public string Step(FlatCall call) => _steps[call];

    public string Step(FlatTest test) => _tests[test].Step;

    public string Word(FlatCall call) => Word(_results[call].Step);

    public string Word(FlatTest test) => Word(_tests[test].Step);

    /// <summary>A test's number, by which <c>SpineDoll1System.GateTest</c> names it; null when no call is right under it.</summary>
    public int? Gating(FlatTest test) => _gated.Contains(test) ? _tests[test].At : null;

    public int Number(FlatTest test) => _tests[test].At;

    /// <summary>Whether a branch is open. Its test's word alone says so: it is closed while an outer branch is.</summary>
    public string Open(Gate gate) => $"({Word(gate.Test)} == {gate.Open}u)";

    /// <summary>A test's step: its word written by <paramref name="write"/> when the branch it stands in is open.</summary>
    public string Test(FlatTest test, string write)
    {
        string step = Step(test);
        string open = $"{OuterOpen(step)} == 0x{Always:X8}u || {Buffer}[{OuterWord(step)}] == {OuterOpen(step)}";
        return $" if ({open}) {write} else {Word(test)} = {Closed};{(_gated.Contains(test) ? $" {GateArgs(step)}();" : "")}";
    }

    /// <summary>The function that works out the args of every batched call right under a test (SpineGateCodegen).</summary>
    public static string GateArgs(string step) => $"_spineGateArgs_{step}";

    /// <summary>The names a step's code has for its own numbers: code that says one is no other step's.</summary>
    public static IEnumerable<string> NumbersOf(string step) => [At(step), OuterWord(step), OuterOpen(step)];

    /// <summary>The place of a step's word.</summary>
    private static string At(string step) => $"_spineWordAt_{step}";

    private static string OuterWord(string step) => $"_spineOuterAt_{step}";

    private static string OuterOpen(string step) => $"_spineOuterOpen_{step}";

    private static string Word(string step) => $"{Buffer}[{At(step)}]";
}
