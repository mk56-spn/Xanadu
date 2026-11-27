using NUnit.Framework;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiThemeTests
{
    [Test]
    public void ThemesDifferOnlyWhereTheyMeanTo()
    {
        Assert.That(UiThemes.Menu.Secondary, Is.EqualTo(UiThemes.Tools.Secondary));
        Assert.That(UiThemes.Hud.Primary, Is.EqualTo(UiThemes.Menu.Primary));
        Assert.That(UiThemes.Hud.Backing.A, Is.EqualTo(0.3f).Within(0.001f));
    }
}
