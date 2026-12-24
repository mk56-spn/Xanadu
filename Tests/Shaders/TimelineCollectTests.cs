using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Tests.Shaders;

/// <summary>
/// The TIMELINE's record (<see cref="TimelineCollect"/>): the marks of the frames that ran, kept over a seek back, dropped
/// where the run takes another way and by a RESET. The GPU's part is a bridge that counts are published to by hand.
/// </summary>
[TestFixture]
public sealed class TimelineCollectTests
{
    private const string Source = """
        event Hit { uint by; }
        singleton Probe { uint hits; }
        void Frame() { Send(); Count(); }
        void Send() { if (frameIndex == 0) cmd.Emit(Hit(1)); }
        void Count(Hit hit) { Probe.hits += 1; }
        """;

    private static SpinePlan _plan = null!;

    [OneTimeSetUp]
    public void Compile()
    {
        SpineBackend.LibraryPath ??= GamePaths.Full("Assets/Shaders/Library");
        _plan = SpineBackend.CompileFrames([("hits.xs", Source)], watch: true);
    }

    /// <summary>A run without a GPU: frame f sends f % 3 Hits, and on frame 4 Space goes down.</summary>
    private sealed class Game
    {
        private readonly GpuBridgeChannel _bridge = new();
        private readonly uint[] _words = new uint[SpineTimeline.Words];

        public TimelineCollect Timeline { get; } = new();
        public InputTape Tape { get; } = new();

        /// <summary>Runs a frame; its counts come back at once, or stay out while <paramref name="late"/>.</summary>
        public void Frame(uint more = 0, bool late = false)
        {
            uint index = (uint)Tape.Position;
            SpineButtonRow[] presses = index == 4 ? [new SpineButtonRow(default, 44, 1, 0, 0, 0), new SpineButtonRow(default, 44, 0, 0, 0, 0)] : [];
            SpineFrame frame = Tape.Next(new SpineFrame(new SpineInputFrame([], default, [], presses, [], default, []), index / 240f, 1 / 240f, 0f, [], []));
            Timeline.Send(_bridge, _plan, frame, index, Tape, cut: false, beat: null);
            uint number = MemoryMarshal.Read<uint>(_bridge.TakeStagedScalars().Single(s => s.Name == SpineTimeline.Run).Bytes.Span);
            Span<uint> row = _words.AsSpan(SpineTimeline.Head + (int)(number % SpineTimeline.Rows) * SpineTimeline.RowWords, SpineTimeline.RowWords);
            row.Clear();
            (row[0], row[1], row[2], row[SpineTimeline.EventsAt]) = (number, index, BitConverter.SingleToUInt32Bits(frame.Time), index % 3 + more);
            _words[0] = number;
            if (late)
                return;
            _bridge.PublishOutbox(SpineTimeline.Outbox, MemoryMarshal.AsBytes(_words.AsSpan()), _words.Length);
            Timeline.Read(_bridge);
        }

        public void Frames(int count)
        {
            for (int i = 0; i < count; i++)
                Frame();
        }

        public List<(uint Frame, string Name, uint Count)> Marks()
        {
            TimelineRecord record = Timeline.Record;
            List<(uint, string, uint)> marks = [];
            for (uint place = record.First; place < record.End; place++)
                marks.Add((record[place].Frame, record.Names[(int)(record[place].What >> 8)], record[place].Count));
            return marks;
        }
    }

    [Test]
    public void AFramesPressesAndEventsAreMarks()
    {
        var game = new Game();
        game.Frames(6);
        Assert.That(game.Marks(), Is.EqualTo(new (uint, string, uint)[] { (1, "Hit", 1), (2, "Hit", 2), (4, "Space", 1), (4, "Hit", 1), (5, "Hit", 2) }));
        Assert.That(game.Timeline.EventRows, Is.EqualTo(new[] { (TimelineCollect.FirstEventRow, "Hit") }));
    }

    [Test]
    public void AFrameIsAddedWhenItsCountsAreBack()
    {
        var game = new Game();
        for (int i = 0; i < 5; i++)
            game.Frame(late: true);
        Assert.That(game.Marks(), Is.Empty);
        game.Frame();
        Assert.That(game.Marks().Select(m => m.Frame), Is.EqualTo(new uint[] { 1, 2, 4, 4, 5 }));
    }

    [Test]
    public void LaterMarksStayAfterASeekUntilTheRunTakesAnotherWay()
    {
        var game = new Game();
        game.Frames(12);
        List<(uint, string, uint)> all = game.Marks();
        game.Tape.Go(3);
        game.Frames(2);
        Assert.That(game.Marks(), Is.EqualTo(all), "the frames ran again as they did");

        game.Tape.Branch();
        game.Frame();
        Assert.That(game.Marks().Select(m => m.Frame), Is.EqualTo(new uint[] { 1, 2, 4, 4, 5 }), "those of the way it left are gone");
    }

    [Test]
    public void AFrameThatDoesSomethingElseIsAnotherWay()
    {
        var game = new Game();
        game.Frames(12);
        game.Tape.Go(5);
        game.Frame(more: 7);
        Assert.That(game.Marks().Select(m => (m.Frame, m.Count)), Is.EqualTo(new (uint, uint)[] { (1, 1), (2, 2), (4, 1), (4, 1), (5, 9) }));
    }

    [Test]
    public void AResetForgetsEverything()
    {
        var game = new Game();
        game.Frames(12);
        game.Tape.Clear();
        game.Frame();
        Assert.That(game.Marks(), Is.Empty);
        game.Frame();
        Assert.That(game.Marks(), Is.EqualTo(new (uint, string, uint)[] { (1, "Hit", 1) }));
    }

    [Test]
    public void AFullRecordDropsTheOldestAndSaysWhereItStarts()
    {
        var record = new TimelineRecord();
        var marks = new TimelineMark[64];
        for (uint f = 0; f < 5000; f++)
            record.Add(f, f, marks, 1);
        Assert.That(record.End, Is.EqualTo(5000u * 64));
        Assert.That(record.End - record.First, Is.LessThanOrEqualTo((uint)TimelineRecord.MostMarks));
        Assert.That(record.Start, Is.EqualTo((float)(record.First / 64)));
        Assert.That(record.Start, Is.GreaterThan(0));
    }
}
