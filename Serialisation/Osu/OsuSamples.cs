using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Serialisation.Osu;

/// <summary>What an object says of its sounds (<c>normalSet:additionSet:index:volume:file</c>); 0 leaves it to the timing point.</summary>
internal readonly record struct OsuSampling(int Set, int Additions, int Index, double Volume, string File)
{
    public static OsuSampling Read(string text)
    {
        string[] parts = text.Split(':');
        return new OsuSampling(OsuFile.Whole(parts, 0, 0), OsuFile.Whole(parts, 1, 0), OsuFile.Whole(parts, 2, 0), OsuFile.Field(parts, 3, 0) / 100,
            parts.Length > 4 ? parts[4].Trim() : "");
    }

    /// <summary>The same with a slider edge's own sets (<c>normalSet:additionSet</c>).</summary>
    public OsuSampling At(string edge)
    {
        string[] parts = edge.Split(':');
        return this with { Set = OsuFile.Whole(parts, 0, 0), Additions = OsuFile.Whole(parts, 1, 0) };
    }
}

/// <summary>
/// Collects what each hit of a map plays, and when its combo goes up. A hit has the map's own sample, where its files have one, and the
/// skin's, so a player can choose between them.
/// </summary>
internal sealed class OsuSamples
{
    /// <summary>The sample every hit plays in a skin that has no others; always the first sound.</summary>
    public const string Hit = "soft-hitnormal";
    private const double Quietest = 0.05;
    private static readonly string[] Sets = ["normal", "normal", "soft", "drum"];
    private static readonly string[] Additions = ["hitwhistle", "hitfinish", "hitclap"];

    private readonly OsuTimings _timings;
    private readonly IReadOnlySet<string> _own, _skin;
    private readonly Dictionary<OsuSound, uint> _places = [];
    private readonly List<OsuHit> _hits = [];
    private readonly List<float> _combo = [];

    /// <param name="own">The names, without their type and in small letters, of the map's own sounds.</param>
    /// <param name="skin">The skin's.</param>
    public OsuSamples(OsuTimings timings, IReadOnlySet<string> own, IReadOnlySet<string> skin)
    {
        (_timings, _own, _skin) = (timings, own, skin);
        Place(new OsuSound(Hit, false));
    }

    public OsuHit[] Hits => [.. _hits.OrderBy(hit => hit.Time)];
    public float[] Combo => [.. _combo.Order()];
    public IReadOnlyList<OsuSound> Sounds => [.. _places.OrderBy(sound => sound.Value).Select(sound => sound.Key)];

    /// <summary>A hit at <paramref name="time"/> (ms), with the additions in <paramref name="bits"/>.</summary>
    public void Add(double time, int bits, OsuSampling sampling)
    {
        _combo.Add((float)(time / 1000));
        OsuTiming point = _timings.Sound(time);
        string file = OsuFile.SoundName(sampling.File);
        if (file.Length > 0 && _own.Contains(file))
        {
            uint place = Place(new OsuSound(file, true));
            _hits.Add(new OsuHit((float)(time / 1000), place, place, Loud(point, sampling)));
            return;
        }

        int set = sampling.Set is >= 1 and <= 3 ? sampling.Set : point.Set;
        Play(time, set, "hitnormal", point, sampling);
        for (int n = 0; n < Additions.Length; n++)
            if ((bits >> n + 1 & 1) != 0)
                Play(time, sampling.Additions is >= 1 and <= 3 ? sampling.Additions : set, Additions[n], point, sampling);
    }

    /// <summary>A slider's tick.</summary>
    public void Tick(double time, OsuSampling sampling)
    {
        _combo.Add((float)(time / 1000));
        OsuTiming point = _timings.Sound(time);
        Play(time, sampling.Set is >= 1 and <= 3 ? sampling.Set : point.Set, "slidertick", point, sampling);
    }

    private void Play(double time, int set, string what, OsuTiming point, OsuSampling sampling)
    {
        int index = sampling.Index > 0 ? sampling.Index : point.Index;
        string own = $"{Sets[set]}-{what}{(index > 1 ? index : "")}";
        // osu!'s own skin has drums; one that hasn't plays its soft sounds, and every hit its one hitnormal.
        string skin = what == "hitnormal" ? Hit : _skin.Contains($"{Sets[set]}-{what}") || set == 1 ? $"{Sets[set]}-{what}" : $"soft-{what}";
        var hit = new OsuHit((float)(time / 1000), index > 0 && _own.Contains(own) ? Place(new OsuSound(own, true)) : OsuHit.None,
            _skin.Contains(skin) ? Place(new OsuSound(skin, false)) : OsuHit.None, Loud(point, sampling));
        if (hit.Own != OsuHit.None || hit.Skin != OsuHit.None)
            _hits.Add(hit);
    }

    private static float Loud(OsuTiming point, OsuSampling sampling) => (float)Math.Clamp(sampling.Volume > 0 ? sampling.Volume : point.Volume, Quietest, 1);

    private uint Place(OsuSound sound)
    {
        if (!_places.TryGetValue(sound, out uint place))
            _places[sound] = place = (uint)_places.Count;
        return place;
    }
}
