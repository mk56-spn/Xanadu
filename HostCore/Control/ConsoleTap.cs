using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Xanadu.Host.Control;

/// <summary>Keeps the last lines the exe wrote to its console, from any thread, while they still go there: what a program driving it is told.</summary>
internal sealed class ConsoleTap
{
    private const int Most = 400;

    private readonly Queue<string> _lines = new();
    private long _written;

    public static ConsoleTap Open()
    {
        var tap = new ConsoleTap();
        Console.SetOut(new Teed(Console.Out, tap));
        Console.SetError(new Teed(Console.Error, tap));
        return tap;
    }

    /// <summary>The lines from number <paramref name="since"/> on that are still kept, and the number the next will have.</summary>
    public (string[] Lines, long Next) Since(long since)
    {
        lock (_lines)
        {
            int skip = (int)Math.Clamp(since - (_written - _lines.Count), 0, _lines.Count);
            string[] all = [.. _lines];
            return (all[skip..], _written);
        }
    }

    private void Add(string line)
    {
        lock (_lines)
        {
            _lines.Enqueue(line);
            _written++;
            if (_lines.Count > Most)
                _lines.Dequeue();
        }
    }

    private sealed class Teed(TextWriter to, ConsoleTap tap) : TextWriter
    {
        private readonly StringBuilder _line = new();

        public override Encoding Encoding => to.Encoding;

        public override void Write(char value)
        {
            to.Write(value);
            Keep(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            to.Write(buffer, index, count);
            foreach (char letter in buffer.AsSpan(index, count))
                Keep(letter);
        }

        public override void Write(string? value)
        {
            to.Write(value);
            foreach (char letter in value ?? "")
                Keep(letter);
        }

        public override void WriteLine(string? value) => Write(value + Environment.NewLine);

        public override void Flush() => to.Flush();

        private void Keep(char letter)
        {
            lock (_line)
            {
                if (letter != '\n')
                {
                    _line.Append(letter);
                    return;
                }
                tap.Add(_line.ToString().TrimEnd('\r'));
                _line.Clear();
            }
        }
    }
}
