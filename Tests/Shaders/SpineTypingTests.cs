using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Host;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Tests.Shaders;

/// <summary>Typed characters and clipboard requests of a world: each request is carried out once, and only while the world has the keyboard.</summary>
[TestFixture, NonParallelizable, FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class SpineTypingTests
{
    private sealed class Entry : ITextEntry
    {
        public string Typed = "";
        public bool Claimed { get; set; }
        public string Clipboard { get; set; } = "";
        public string TakeTyped() => (Typed, Typed = "").Item1;
    }

    private readonly GpuBridgeChannel _bridge = new();
    private readonly SpineTyping _typing = new();
    private readonly Entry _entry = new();
    private ITextEntry _before = null!;

    [SetUp]
    public void Use() => (_before, HostPlatform.TextEntry) = (HostPlatform.TextEntry, _entry);

    [TearDown]
    public void Drop() => HostPlatform.TextEntry = _before;

    private string Frame(SpineTyping.Request request, bool keys = true, string copied = "")
    {
        _bridge.ReadOutbox(new OutboxId<SpineTyping.Request>("typingRequest"));
        _bridge.ReadOutbox(new OutboxId<uint>("copiedText"));
        _bridge.PublishOutbox("typingRequest", MemoryMarshal.AsBytes<SpineTyping.Request>([request]), 1);
        uint[] points = [.. copied.EnumerateRunes().Select(r => (uint)r.Value)];
        _bridge.PublishOutbox("copiedText", MemoryMarshal.AsBytes<uint>(points), points.Length);
        return string.Concat(_typing.Take(_bridge, keys).Select(p => char.ConvertFromUtf32((int)p)));
    }

    [Test]
    public void TypingIsOnOnlyWhileTheWorldAsksAndHasTheKeyboard()
    {
        _entry.Typed = "early";
        Assert.That(Frame(new(0, 0, 0, 0)), Is.Empty);
        Assert.That(_entry.Claimed, Is.False);
        _entry.Typed = "";
        Frame(new(1, 0, 0, 0));
        Assert.That(_entry.Claimed, Is.True);
        _entry.Typed = "hé😀";
        Assert.That(Frame(new(1, 0, 0, 0)), Is.EqualTo("hé😀"));
        Frame(new(1, 0, 0, 0), keys: false);
        Assert.That(_entry.Claimed, Is.False);
        Frame(new(1, 0, 0, 0));
        _typing.Stop();
        Assert.That(_entry.Claimed, Is.False);
    }

    [Test]
    public void APasteIsTypedOnceAndACopyIsSetOnce()
    {
        _entry.Clipboard = "a\nb";
        Assert.That(Frame(new(1, 3, 2, 0)), Is.Empty, "counts from before the first read ask for nothing");
        Assert.That(Frame(new(1, 4, 2, 0)), Is.EqualTo("a b"));
        Assert.That(Frame(new(1, 4, 2, 0)), Is.Empty);
        Frame(new(1, 4, 3, 2), copied: "héllo");
        Assert.That(_entry.Clipboard, Is.EqualTo("hé"));
        _entry.Clipboard = "other";
        Frame(new(1, 4, 3, 2), copied: "héllo");
        Assert.That(Frame(new(1, 1, 1, 2)), Is.Empty, "a rewound world's counts ask for nothing");
        Assert.That(_entry.Clipboard, Is.EqualTo("other"));
    }
}
