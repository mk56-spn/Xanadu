using System;
using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The words an archetype keeps a row beside its components (Docs/xslang/frame-lists.md §7.9): when a watched component was last written, and
/// whether a component, a tag or the entity whole is switched off. Each is a column of its own, there when the archetype has the kind it is about, so it
/// moves with the row, and a program that watches and switches nothing has none.
/// </summary>
public sealed class SpineRowNotes(IReadOnlyList<int> codes) : IEquatable<SpineRowNotes>
{
    /// <summary>The most a world keeps: its header has a word for the last write of each.</summary>
    public const int Most = 64;

    /// <summary>The most systems with a <c>[Changed]</c> parameter.</summary>
    public const int MostWatchers = 64;

    /// <summary>Words of the world's header: the count of runs, each note's last write, and each watcher's last run and the one before.</summary>
    public const int MetaWords = 4 + Most + 2 * MostWatchers;

    public static readonly SpineRowNotes None = new([]);

    /// <summary>The code of the note that says whether the entity whole is off.</summary>
    private const int WholeCode = 0;

    /// <summary>What each is about, as the shaders read it: twice (its kind + 1), and one more when it is the kind's last write.</summary>
    public IReadOnlyList<int> Codes { get; } = codes;

    public int Count => Codes.Count;

    public bool Equals(SpineRowNotes? other) => other is not null && Codes.SequenceEqual(other.Codes);
    public override bool Equals(object? obj) => Equals(obj as SpineRowNotes);
    public override int GetHashCode() => Codes.Aggregate(17, HashCode.Combine);
    public override string ToString() => string.Join(",", Codes);

    /// <summary>Which note is the last write of a kind, and which says whether it is off; -1 when the world keeps none.</summary>
    public int Written(int kind) => At(2 * (kind + 1) + 1);
    public int Off(int kind) => At(2 * (kind + 1));

    /// <summary>Whether an entity whole can be off.</summary>
    public bool Entities => At(WholeCode) >= 0;

    /// <summary>The first of the last writes, which stand after the rest.</summary>
    public int FirstWritten => Codes.TakeWhile(c => (c & 1) == 0).Count();

    private int At(int code)
    {
        for (int i = 0; i < Codes.Count; i++)
            if (Codes[i] == code)
                return i;
        return -1;
    }

    internal static SpineRowNotes Of(IReadOnlyList<SpineComponentSlot> components, IReadOnlyList<SpineTagBit> tags, bool entities)
    {
        List<int> codes = entities ? [WholeCode] : [];
        codes.AddRange(components.Where(c => c.CanSwitch).Select(c => 2 * (c.Kind + 1)));
        codes.AddRange(tags.Where(t => t.CanSwitch).Select(t => 2 * (t.Kind + 1)));
        codes.AddRange(components.Where(c => c.Watched).Select(c => 2 * (c.Kind + 1) + 1));
        return codes.Count <= Most ? new SpineRowNotes(codes)
            : throw new XSlang.XsError("spine", 0, $"a world watches and switches {Most} components and tags at most; this one has {codes.Count}");
    }

    /// <summary>The link constants of a component's or a tag's notes: which column each is.</summary>
    public static string WrittenName(string name) => $"_spineNoteWritten_{name}";
    public static string OffName(string name) => $"_spineNoteOff_{name}";

    /// <summary>In the runtime module: a note's place and value, a write noted, and the entity whole turned off and on.</summary>
    internal static string Runtime => $$"""
        /// Where a row's note is; the void (written, never read) when its archetype keeps none.
        uint* _spineNoteAt(uint a, uint row, uint note)
        {
            uint* r = _spineArch(select(a == SPINE_NONE, 0u, a));
            uint per = r[SPINE_A_NOTE + note], block = r[SPINE_A_BLOCK];
            bool none = or(a == SPINE_NONE, or(per == SPINE_NONE, block == SPINE_NONE));
            return (uint*)(_spinePoolAt() + uint64_t(select(none, 0u, block + r[SPINE_A_CAP] * per + row * 4u)));
        }
        bool _spineNoteIs(uint a, uint note) { return and(a != SPINE_NONE, _spineArch(select(a == SPINE_NONE, 0u, a))[SPINE_A_NOTE + note] != SPINE_NONE); }
        SpinePlace _spineRowHere(uint a, uint row) { SpinePlace p; p.arch = a; p.row = row; return p; }
        /// Whether a row's note says off; not when its archetype keeps none.
        bool _spineOffAt(uint a, uint row, uint note) { return _spineNoteIs(a, note) && *_spineNoteAt(a, row, note) != 0u; }
        /// 1 in a system that watches: what it writes itself is no news to it, but is to every other.
        static uint _spineOwnRun = 0u;
        /// Notes that a row's component was written now.
        void _spineWrote(uint a, uint row, uint note)
        {
            uint now = _spineWorld()->changeRuns - _spineOwnRun;
            *_spineNoteAt(a, row, note) = now;
            _spineWorld()->noteWritten[note] = now;
        }

        """;

    /// <summary>In the runtime module of a world where an entity whole can be off: that is always its first note.</summary>
    internal const string Whole = """
        /// Off, no system or look runs for the entity; it stays where it is, and code can still reach it.
        void switchOff(Entity e) { SpinePlace p = _spinePlaceOf(e); *_spineNoteAt(p.arch, p.row, 0u) = 1u; }
        bool isOff(Entity e) { SpinePlace p = _spinePlaceOf(e); return _spineOffAt(p.arch, p.row, 0u); }
        /// On again: a system that watches one of its components sees it as written.
        void switchOn(Entity e)
        {
            SpinePlace p = _spinePlaceOf(e);
            if (!_spineOffAt(p.arch, p.row, 0u)) return;
            *_spineNoteAt(p.arch, p.row, 0u) = 0u;
            for (uint n = SPINE_NOTES_WRITTEN; n < SPINE_NOTES; n++) if (_spineNoteIs(p.arch, n)) _spineWrote(p.arch, p.row, n);
        }

        """;

    /// <summary>In the plan module, for what goes by a kind only known when the frame runs, and for playback.</summary>
    internal string Tables(SpineTables tables)
    {
        tables.Add("NoteCodes", Codes.Select(c => $"{c}u"));
        tables.Number("_spineSwitchesEntities", Entities ? 1 : 0);
        return Moves;
    }

    private const string Moves = """
        /// Notes that an entity's component was written, by its kind.
        void _spineWroteKind(uint id, uint kind)
        {
            for (uint n = 0u; n < SPINE_NOTES; n++)
                if (_spineNoteCodes()[n] == 2u * kind + 3u) { SpinePlace p = _spinePlaceOf(id); _spineWrote(p.arch, p.row, n); }
        }
        /// Whether an entity has a kind and it is off.
        bool _spineKindOff(uint id, uint kind)
        {
            for (uint n = 0u; n < SPINE_NOTES; n++)
                if (_spineNoteCodes()[n] == 2u * kind + 2u) { SpinePlace p = _spinePlaceOf(id); return _spineOffAt(p.arch, p.row, n); }
            return false;
        }
        /// The notes of a row that arrives in archetype `t`: what it had, else written now and on.
        void _spineMoveNotes(uint old, uint from, uint t, uint to)
        {
            for (uint n = 0u; n < SPINE_NOTES; n++)
            {
                if (!_spineNoteIs(t, n)) continue;
                if (_spineNoteIs(old, n)) *_spineNoteAt(t, to, n) = *_spineNoteAt(old, from, n);
                else if (n >= SPINE_NOTES_WRITTEN) _spineWrote(t, to, n);
                else *_spineNoteAt(t, to, n) = 0u;
            }
        }

        """;

    /// <summary>A component's own, in its unit's module: a write noted, its row handed out to be written, and off and on.</summary>
    internal static string Component(SpineComponentSlot c, bool indexed)
    {
        string n = c.Name, wrote = WrittenName(n), at = indexed ? $"_spineAtWrite_{n}" : $"_spineAt_{n}";
        string watched = !c.Watched ? "" : $$"""
            void _spineWrote_{{n}}(SpinePlace p) { if (_spineNoteIs(p.arch, {{wrote}})) _spineWrote(p.arch, p.row, {{wrote}}); }
            {{n}}* _spineChange_{{n}}(uint id) { _spineWrote_{{n}}(_spinePlaceOf(id)); return {{at}}(id); }
            {{n}}* _spineChange_{{n}}(Entity e) { _spineWrote_{{n}}(_spinePlaceOf(e)); return {{at}}(e); }
            {{n}}* _spineChange_{{n}}(SpinePlace p) { _spineWrote_{{n}}(p); return _spineAt_{{n}}(p); }
            bool _spineDiffer_{{n}}({{n}} a, {{n}} b)
            {
                uint[(sizeof({{n}}) + 3) / 4] x = reinterpret<uint[(sizeof({{n}}) + 3) / 4]>(a), y = reinterpret<uint[(sizeof({{n}}) + 3) / 4]>(b);
                bool differ = false;
                [unroll] for (int w = 0; w < (sizeof({{n}}) + 3) / 4; w++) differ = or(differ, x[w] != y[w]);
                return differ;
            }

            """;
        return watched + (c.CanSwitch ? Switches(n, c.Watched ? $" _spineWrote(p.arch, p.row, {wrote});" : "") : "");
    }

    /// <summary>A component's or a tag's off and on.</summary>
    /// <param name="wrote">What else switching it on does.</param>
    internal static string Switches(string n, string wrote = "") => $$"""
        void _spineSwitchOff_{{n}}(Entity e) { SpinePlace p = _spinePlaceOf(e); *_spineNoteAt(p.arch, p.row, {{OffName(n)}}) = 1u; }
        void _spineSwitchOn_{{n}}(Entity e) { SpinePlace p = _spinePlaceOf(e); if (!_spineOffAt(p.arch, p.row, {{OffName(n)}})) return; *_spineNoteAt(p.arch, p.row, {{OffName(n)}}) = 0u;{{wrote}} }
        bool _spineIsOff_{{n}}(Entity e) { SpinePlace p = _spinePlaceOf(e); return _spineOffAt(p.arch, p.row, {{OffName(n)}}); }

        """;
}
