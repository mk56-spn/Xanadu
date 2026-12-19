using System.Linq;
using NUnit.Framework;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tests.Shaders;

/// <summary>
/// The code's tabs and status bar as rows for the IDE's frame-list world (<see cref="IdeCodeChromeLink"/>): flags,
/// counts and words where <c>ide.code_tabs</c> and <c>ide.code_status</c> read them, and its asks read back.
/// </summary>
[TestFixture]
public sealed class IdeCodeChromeLinkTests
{
    private static string Words(IdeDockRow[] rows, int from, int rowCount, uint count) =>
        new([.. rows.Skip(from).Take(rowCount).SelectMany(r => new[] { r.X, r.Y, r.Z, r.W })
            .SelectMany(w => Enumerable.Range(0, 4).Select(i => (char)((w >> (i * 8)) & 0xFF))).Take((int)count)]);

    [Test]
    public void AStripsTabsGoWhereTheWorldReadsThem()
    {
        var link = new IdeCodeChromeLink();
        link.Show([new IdeCodeStrip(true, true, false, "read-only library · type to unlock",
            [new IdeCodeTab("hud.xs", false, false), new IdeCodeTab("frame.xs", true, true)])]);
        (IdeDockRow[] strips, IdeDockRow[] tabs, _) = link.Rows;
        Assert.That(strips[0], Is.EqualTo(new IdeDockRow(1 | 2 | 4, 2, 33, 0)));
        Assert.That(Words(strips, 1, 4, strips[0].Z), Is.EqualTo("read-only library, type to unlock"));
        Assert.That(strips[5].X, Is.Zero, "the second view is hidden");
        Assert.That(tabs[3], Is.EqualTo(new IdeDockRow(1 | 2, 8, 0, 0)));
        Assert.That(Words(tabs, 4, 2, tabs[3].Y), Is.EqualTo("frame.xs"));
    }

    [Test]
    public void TheStatusBarSaysTheCaretFromOne()
    {
        var link = new IdeCodeChromeLink();
        link.Status("compiled × 2", new Color(1f, 0f, 0f, 1f), 11, 3);
        IdeDockRow[] status = link.Rows.Status;
        Assert.That(status[0], Is.EqualTo(new IdeDockRow(12, 0xFF0000FFu, 12, 4)));
        Assert.That(Words(status, 1, 8, status[0].X), Is.EqualTo("compiled x 2"));
    }

    [Test]
    public void AnAskSaysItsViewAndTab()
    {
        Assert.That(IdeCodeAsk.Of(1, (1 << 8) | 3), Is.EqualTo(new IdeCodeAsk(IdeCodeVerb.CloseTab, 1, 3)));
        Assert.That(IdeCodeAsk.Of(9, 0), Is.Null);
    }
}
