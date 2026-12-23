using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A value of the running game by its name, for FIND, BREAK WHEN and HISTORY (<see cref="WatchSearch"/>): a singleton's field
/// (<c>Play.combo</c>), a component's field on the entity INSPECT picked (<c>Health.now</c>), or on a singleton that is
/// itself an entity (<c>Player.Health.now</c>); <c>.x</c> to <c>.w</c> after it is one number of a vector.
/// </summary>
internal sealed record WatchedValue(string Name, SpineWatchTarget Target)
{
    private const string Channels = "xyzw";
    private const int MostNamed = 8;

    /// <summary>The value <paramref name="path"/> names, or why there is none. <paramref name="picked"/>: the picked entity's id and revision.</summary>
    public static (WatchedValue? Value, string? Problem) Of(SpinePlan plan, string path, (uint Id, uint Revision)? picked)
    {
        if (Longest(path, plan.Buffers.Where(b => b.Singleton && !b.Hidden), b => b.Shown) is var (singleton, rest))
            return IsEntity(singleton) ? OnSingletonEntity(plan, singleton, path, rest) : Field(path, singleton.Shown, rest, singleton.Fields,
                slot => new SpineWatchTarget(SpineWatchPlace.Buffer, singleton.BdaSlot, 0, 0, 0, slot));
        if (Longest(path, plan.Components, c => c.Name) is var (component, field))
            return picked is not var (id, revision) ? (null, $"{component.Name} is a component: pick an entity that has it in INSPECT first")
                : Field(path, component.Name, field, component.Fields, slot => new SpineWatchTarget(SpineWatchPlace.Component, 0, component.Kind, id, revision, slot));
        return (null, $"nothing is named {path.Split('.')[0]}. {Listed("Singletons", plan.Buffers.Where(b => b.Singleton && !b.Hidden).Select(b => b.Shown))}");
    }

    /// <summary>Whether a singleton is an entity of its own: its buffer holds just the handle.</summary>
    public static bool IsEntity(SpineBufferSlot singleton) => singleton.Type == "Entity";

    private static (WatchedValue?, string?) OnSingletonEntity(SpinePlan plan, SpineBufferSlot singleton, string path, string rest)
    {
        SpineWatchTarget On(SpineComponentSlot component, SpineFieldSlot slot) => new(SpineWatchPlace.SingletonEntity, singleton.BdaSlot, component.Kind, 0, 0, slot);
        if (Longest(rest, plan.Components, c => c.Name) is var (component, field))
            return Field(path, component.Name, field, component.Fields, slot => On(component, slot));
        string first = rest.Split('.')[0];
        SpineComponentSlot[] holders = [.. plan.Components.Where(c => c.Fields.Keys.Any(k => k == first || k.StartsWith(first + ".", StringComparison.Ordinal)))];
        return holders is [var only] ? Field(path, singleton.Shown, rest, only.Fields, slot => On(only, slot))
            : (null, $"{singleton.Shown} is an entity: name the component too, as {singleton.Shown}.Component.field");
    }

    private static (WatchedValue?, string?) Field(string path, string owner, string name, IReadOnlyDictionary<string, SpineFieldSlot> fields, Func<SpineFieldSlot, SpineWatchTarget> target)
    {
        string named = Listed("Its fields", fields.Keys);
        if (name.Length == 0)
            return (null, $"{owner} needs a field, as {owner}.field. {named}");
        if (!fields.TryGetValue(name, out SpineFieldSlot slot))
        {
            int channel = name.Length > 2 && name[^2] == '.' ? Channels.IndexOf(name[^1]) : -1;
            if (channel < 0 || !fields.TryGetValue(name[..^2], out slot) || slot.Size <= 4)
                return (null, $"{owner} has no field {name}. {named}");
            if ((channel + 1) * 4 > slot.Size)
                return (null, $"{owner}.{name[..^2]} has {slot.Size / 4} numbers, so no .{name[^1]}");
            slot = slot with { Offset = slot.Offset + channel * 4, Size = 4 };
        }
        if (slot.Offset % 4 != 0 || slot.Size % 4 != 0 || slot.Size > SpineWatch.MostValueWords * 4)
            return (null, $"{owner}.{name} takes {slot.Size} bytes; only values of one to four 4-byte numbers can be followed");
        return (new WatchedValue(path, target(slot)), null);
    }

    /// <summary>The longest name <paramref name="path"/> starts with, and what follows its dot (names of a module's have dots of their own).</summary>
    private static (T Of, string After)? Longest<T>(string path, IEnumerable<T> among, Func<T, string> name) where T : class =>
        among.Where(t => path == name(t) || path.StartsWith(name(t) + ".", StringComparison.Ordinal)).MaxBy(t => name(t).Length) is { } found
            ? (found, path.Length > name(found).Length ? path[(name(found).Length + 1)..] : "") : null;

    private static string Listed(string what, IEnumerable<string> names)
    {
        string[] all = [.. names.Order(StringComparer.Ordinal)];
        return all.Length == 0 ? $"{what}: none" : $"{what}: {string.Join(", ", all.Take(MostNamed))}{(all.Length > MostNamed ? $" and {all.Length - MostNamed} more" : "")}";
    }
}

/// <summary>A comparison typed over the running game, <c>Play.combo == 0</c>: a value (<see cref="WatchedValue"/>), a test and a number.</summary>
internal sealed record WatchCondition(string Text, WatchedValue Value, SpineWatchTest Test, uint Literal)
{
    private static readonly (string Sign, SpineWatchTest Test)[] Signs =
    [
        ("==", SpineWatchTest.Equal), ("!=", SpineWatchTest.NotEqual), ("<=", SpineWatchTest.LessEqual), (">=", SpineWatchTest.GreaterEqual),
        ("<", SpineWatchTest.Less), (">", SpineWatchTest.Greater),
    ];

    private const string Example = "write a condition, as Play.combo == 0";

    /// <summary>What <paramref name="text"/> says, or what is wrong with it.</summary>
    public static (WatchCondition? Condition, string? Problem) Of(SpinePlan plan, string text, (uint Id, uint Revision)? picked)
    {
        text = text.Trim();
        int at = text.IndexOfAny(['=', '!', '<', '>']);
        if (text.Length == 0 || at < 0)
            return (null, text.Length == 0 ? Example : $"{text} compares nothing: {Example}");
        if (Signs.FirstOrDefault(s => text.AsSpan(at).StartsWith(s.Sign, StringComparison.Ordinal)) is not { Sign: { } sign } signed)
            return (null, text[at] == '=' ? "= sets a value; compare with ==" : Example);
        string name = text[..at].Trim(), literal = text[(at + sign.Length)..].Trim();
        if (name.Length == 0 || literal.Length == 0)
            return (null, Example);
        (WatchedValue? value, string? problem) = WatchedValue.Of(plan, name, picked);
        if (value is null)
            return (null, problem);
        if (value.Target.Field.Size > 4)
            return (null, $"{name} is {value.Target.Field.Size / 4} numbers: compare one of them, as {name}.x");
        (uint bits, string? wrong) = Number(name, literal, value.Target.Type);
        return wrong is null ? (new WatchCondition($"{name} {sign} {literal}", value, signed.Test, bits), null) : (null, wrong);
    }

    private static (uint Bits, string? Problem) Number(string name, string literal, SpineWatchType type)
    {
        CultureInfo plain = CultureInfo.InvariantCulture;
        if (type == SpineWatchType.Float)
            return float.TryParse(literal.EndsWith('f') ? literal[..^1] : literal, NumberStyles.Float, plain, out float number)
                ? (BitConverter.SingleToUInt32Bits(number), null) : (0, $"{name} is a number with a fraction; {literal} is no number");
        if (literal is "true" or "false")
            return (literal == "true" ? 1u : 0u, null);
        bool hex = literal.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (!long.TryParse(hex ? literal[2..] : literal.TrimEnd('u'), hex ? NumberStyles.HexNumber : NumberStyles.AllowLeadingSign, plain, out long whole))
            return (0, $"{name} is a whole number; {literal} isn't one");
        (long least, long most) = type == SpineWatchType.Int ? ((long)int.MinValue, (long)int.MaxValue) : (0L, (long)uint.MaxValue);
        return whole >= least && whole <= most ? ((uint)whole, null) : (0, $"{name} holds {least} to {most}, never {literal}");
    }
}
