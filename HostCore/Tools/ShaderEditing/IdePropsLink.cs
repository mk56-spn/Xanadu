using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary><c>ide.properties</c>' <c>PropRow</c>: one line of the selected widget's properties, and what it is set with.</summary>
[StructLayout(LayoutKind.Sequential)]
internal record struct IdePropRow
{
    /// <summary>A section's heading, up to four numbers, a switch, a choice from a list, one shown as buttons side by side, and a line of text.</summary>
    public const uint Section = 0, Numbers = 1, Toggle = 2, Choice = 3, Segments = 4, Text = 5;

    /// <summary>A choice's options have a colour of the theme, or an icon, each its own place in the list.</summary>
    public const uint Swatches = 1, Icons = 2;

    private uint _label0, _label1, _label2, _label3, _label4, _label5, _label6, _label7;

    /// <summary>The numbers; or the option's place in the row's list (-1 for none of them), 1 for a switch that is on, or which of the texts it is.</summary>
    public Vector4 Value { get; set; }
    public uint Kind { get; init; }

    /// <summary>How many numbers; a section's own number, which it stays folded by.</summary>
    public uint Count { get; init; }

    /// <summary>The first of its options among them all, and how many it has.</summary>
    public uint First { get; init; }
    public uint Options { get; init; }

    /// <summary>What a number changes by for a pixel of dragging, its range, and its digits after the point; for a choice, how many columns its list has.</summary>
    public float Step { get; init; }
    public float Minimum { get; init; }
    public float Maximum { get; init; }
    public ushort Detail { get; init; }
    public ushort Marks { get; init; }

    public string Label
    {
        init
        {
            Span<uint> words = MemoryMarshal.CreateSpan(ref _label0, 8);
            for (int i = 0; i < Math.Min(value.Length, 32); i++)
                words[i >> 2] |= (uint)(value[i] is >= ' ' and <= '~' ? value[i] : '?') << ((i & 3) * 8);
        }
    }
}

/// <summary>
/// The selected widget's properties on their way to the IDE's world (<c>Assets/Shaders/Spine/ide/properties.xs</c>), every
/// frame. What is set there comes back as acts of the section's (<see cref="DesignAct.SetProp"/>), by the row's place and the
/// <see cref="Number"/> the rows had.
/// </summary>
internal sealed class IdePropsLink
{
    /// <summary>Rows the panel has, and characters a text of them holds.</summary>
    public const int Most = 80, TextChars = 64;
    private const int OptionWords = 4;
    private static readonly InboxId<IdePropRow> RowsInbox = new("idePropRows");
    private static readonly InboxId<IdeDockRow> AtInbox = new("idePropAt"), OptionsInbox = new("idePropOptions"), TextInbox = new("idePropTexts");

    private IdeDockRow[] _options = [];

    /// <summary>The rows, and a number that changes with what they are, not with their values.</summary>
    public IdePropRow[] Rows { get; set; } = [];
    public uint Number { get; set; }

    /// <summary>What a text row's value is the place of: the widget's name and its words.</summary>
    public string[] Texts { get; } = ["", ""];

    /// <summary>Every list's options, one after the other: their names, of up to sixteen characters.</summary>
    public IReadOnlyList<string> Options
    {
        set => _options = [.. value.Select(name => MemoryMarshal.Cast<uint, IdeDockRow>(Packed(name, OptionWords))[0])];
    }

    public void Send(IGpuBridge bridge)
    {
        int rows = Math.Min(Rows.Length, Most);
        bridge.WriteInbox(AtInbox, 1)[0] = new IdeDockRow(Number, (uint)rows, 0, 0);
        Rows.AsSpan(0, rows).CopyTo(bridge.WriteInbox(RowsInbox, rows));
        _options.CopyTo(bridge.WriteInbox(OptionsInbox, _options.Length));
        Span<uint> texts = MemoryMarshal.Cast<IdeDockRow, uint>(bridge.WriteInbox(TextInbox, Texts.Length * TextChars / 16));
        for (int i = 0; i < Texts.Length; i++)
            Packed(Texts[i], TextChars / 4).CopyTo(texts[(i * TextChars / 4)..]);
    }

    /// <summary>Characters as a <c>Text</c> has them: the font's codes, four a word, low byte first.</summary>
    public static uint[] Packed(string text, int words)
    {
        uint[] packed = new uint[words];
        for (int i = 0; i < Math.Min(text.Length, words * 4); i++)
            packed[i >> 2] |= (uint)SpineFontStrip.CodeOf(text[i]) << ((i & 3) * 8);
        return packed;
    }

    /// <summary>The characters of a <c>Text</c>'s words, up to <paramref name="count"/> or the first 0.</summary>
    public static string Unpacked(ReadOnlySpan<uint> words, int count = TextChars)
    {
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < Math.Min(count, words.Length * 4); i++)
        {
            uint code = (words[i >> 2] >> ((i & 3) * 8)) & 0xFF;
            if (code == 0)
                break;
            text.Append(code < 127 ? (char)code : code - 127 < SpineFontStrip.ExtraCount ? SpineFontStrip.Extras[(int)code - 127] : '?');
        }

        return text.ToString();
    }
}
