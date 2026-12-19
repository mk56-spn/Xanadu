using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Serialisation.Simfiles;

public enum SimNoteKind
{
    Tap,
    Hold,
    Roll,
    Mine,
}

/// <summary>
/// One note, its place counted in rows (48ths of a beat). A hold or a roll ends at <paramref name="EndRow"/>; any other
/// kind ends where it starts.
/// </summary>
public readonly record struct SimNote(int Row, int Lane, SimNoteKind Kind, int EndRow);

/// <summary>
/// A 4-lane chart's notes: measures split by commas, each of any number of evenly spaced lines, one character a lane.
/// </summary>
public static class SimNotes
{
    public const int Lanes = 4;

    private const int RowsPerMeasure = 192;

    /// <summary>The notes by row, then lane, with at most one in each. Lifts and fakes are left out, and said.</summary>
    public static (SimNote[] Notes, List<string> Problems) Read(string text)
    {
        var problems = new List<string>();
        var notes = new SortedDictionary<(int Row, int Lane), SimNote>();
        // The hold or roll still open in each lane.
        var heads = new SimNote?[Lanes];
        int lifts = 0, fakes = 0;

        string[] measures = text.Split(',');
        for (int measure = 0; measure < measures.Length; measure++)
        {
            string[] lines = measures[measure].Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            for (int line = 0; line < lines.Length; line++)
            {
                // Nearest row, a half to the even one, as StepMania rounds.
                int row = measure * RowsPerMeasure + (int)Math.Round((double)RowsPerMeasure * line / lines.Length, MidpointRounding.ToEven);
                int lane = 0;
                foreach (char cell in Cells(lines[line]))
                {
                    if (lane == Lanes)
                        break;
                    Place(cell, row, lane++);
                }
            }
        }

        foreach (SimNote? head in heads)
            Drop(head);
        if (lifts + fakes > 0)
            problems.Add($"{lifts} lifts and {fakes} fakes are left out");
        return ([.. notes.Values], problems);

        void Place(char cell, int row, int lane)
        {
            switch (cell)
            {
                case '0' or 'K' or 'A': // nothing, or a keysound or attack that isn't hit
                    return;
                case '3':
                    if (heads[lane] is { } head)
                        notes[(head.Row, lane)] = head with { EndRow = row };
                    else
                        problems.Add($"beat {row / 48f}, lane {lane + 1}: an end with no hold");
                    heads[lane] = null;
                    return;
                case 'L' or 'l':
                    lifts++;
                    return;
                case 'F' or 'f':
                    fakes++;
                    return;
            }

            SimNoteKind? kind = cell switch
            {
                '1' => SimNoteKind.Tap,
                '2' => SimNoteKind.Hold,
                '4' => SimNoteKind.Roll,
                'M' or 'm' => SimNoteKind.Mine,
                _ => null,
            };
            if (kind is not { } made)
            {
                problems.Add($"beat {row / 48f}, lane {lane + 1}: '{cell}' isn't a note");
                return;
            }

            // A note inside an open hold means the hold's end was never written.
            Drop(heads[lane]);
            var note = new SimNote(row, lane, made, row);
            heads[lane] = made is SimNoteKind.Hold or SimNoteKind.Roll ? note : null;
            if (heads[lane] is null)
                notes[(row, lane)] = note;
        }

        void Drop(SimNote? head)
        {
            if (head is { } open)
                problems.Add($"beat {open.Row / 48f}, lane {open.Lane + 1}: a {(open.Kind == SimNoteKind.Roll ? "roll" : "hold")} with no end is left out");
        }
    }

    /// <summary>A line's characters, without the keysounds and attacks some files write after a note in brackets.</summary>
    private static IEnumerable<char> Cells(string line)
    {
        char close = '\0';
        foreach (char c in line)
        {
            if (close != '\0')
                close = c == close ? '\0' : close;
            else if (c is '[' or '{' or '<')
                close = c == '[' ? ']' : c == '{' ? '}' : '>';
            else if (!char.IsWhiteSpace(c))
                yield return c;
        }
    }
}
