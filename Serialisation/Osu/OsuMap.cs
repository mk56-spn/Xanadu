using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Xanadu.Serialisation.Osu;

/// <summary>What an object is, as <c>engine.osu</c> numbers it.</summary>
public enum OsuKind : uint
{
    Circle,
    Slider,
    Spinner,
}

/// <summary>
/// A hit object in playfield units and seconds, moved by osu!'s stacking. <paramref name="Combo"/> counts the combos (and those a mapper skips),
/// <paramref name="Number"/> is the one it shows, <paramref name="Slides"/> how often a slider's ball goes along it. Its curve is
/// <paramref name="Pieces"/> + 1 points from <paramref name="Curve"/> on.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct OsuObject(Vector2 Head, float Start, float End, OsuKind Kind, uint Combo, uint Number, uint Slides, uint Curve, uint Pieces);

/// <summary>A sound of a hit: the map's own sample and the skin's, as places in <see cref="OsuMap.Sounds"/> (<see cref="None"/> for neither).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct OsuHit(float Time, uint Own, uint Skin, float Volume)
{
    public const uint None = uint.MaxValue;
}

/// <summary>A part of kiai time, with one of its beats and the seconds from one to the next.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct OsuKiai(float Start, float End, float FirstBeat, float Beat);

[StructLayout(LayoutKind.Sequential)]
public readonly record struct OsuBreak(float Start, float End);

/// <summary>A sample: the name of a file, without its type, in the map's own files or the skin's.</summary>
public readonly record struct OsuSound(string Name, bool Own);

/// <summary>
/// One difficulty of an osu! map, ready to play. <paramref name="Combo"/> is when the combo goes up: circles, spinners, and sliders' heads,
/// ticks, turns and ends. <paramref name="Radius"/> is a circle's, in playfield units.
/// </summary>
public sealed record OsuMap(
    string Audio,
    float Radius,
    float CircleSize,
    float ApproachRate,
    bool Letterbox,
    Vector4 Border,
    IReadOnlyList<Vector4> Colours,
    OsuObject[] Objects,
    Vector2[] Curves,
    OsuHit[] Hits,
    float[] Combo,
    OsuKiai[] Kiai,
    OsuBreak[] Breaks,
    IReadOnlyList<OsuSound> Sounds);

/// <summary>A difficulty as a list of maps shows it. <paramref name="Key"/> opens it.</summary>
public sealed record OsuListed(string Key, string Title, string Artist, string Version, string Creator, int Objects, float Seconds);

/// <summary>A map ready to play, with the files of its song and of each of its <see cref="OsuMap.Sounds"/>.</summary>
public sealed record OsuPlay(OsuMap Map, string AudioFile, IReadOnlyList<string> SoundFiles);

/// <summary>The osu! maps the player has, which Storage reads.</summary>
public interface IOsuMaps
{
    /// <summary>Every difficulty there, those of the newest file first and its biggest first, and what is left out for being broken.</summary>
    (IReadOnlyList<OsuListed> Maps, IReadOnlyList<string> Problems) List();

    /// <summary>A listed difficulty; null when it is gone.</summary>
    OsuPlay? Open(string key);
}

/// <summary>Where a world's osu! maps come from: set by Storage with the game's files.</summary>
public static class OsuMaps
{
    public static IOsuMaps? Store { get; private set; }

    public static void Use(IOsuMaps? store) => Store = store;
}
