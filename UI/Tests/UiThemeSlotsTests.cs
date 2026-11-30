using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiThemeSlotsTests
{
    private static readonly Color Set = new(0.25f, 0.5f, 0.75f, 0.9f);

    [Test]
    public void EverySettableSlotTakesItsColourAndLeavesTheRest()
    {
        UiThemeRoles theme = UiThemes.Tools;
        foreach (UiThemeSlot slot in UiThemeSlots.All)
        {
            UiThemeRoles changed = UiThemeSlots.With(theme, slot.Slot, Set);
            Assert.That(UiThemeSlots.Get(changed, slot.Slot), Is.EqualTo(Set), slot.Name);
            foreach (UiThemeSlot other in UiThemeSlots.All)
                if (other.Slot != slot.Slot)
                    Assert.That(UiThemeSlots.Get(changed, other.Slot), Is.EqualTo(UiThemeSlots.Get(theme, other.Slot)), $"{slot.Name} moved {other.Name}");
        }
    }

    [Test]
    public void ARestyledRowIsWhatItsNodesWear()
    {
        var store = new EntityStore();
        Entity node = store.CreateEntity(new UiThemeScope(UiThemes.IndexOf(UiThemes.Tools)));
        UiThemeRoles look = UiThemePresets.Compose(UiThemePresets.Interface[1].Look, UiThemePresets.Code[1].Look);
        try
        {
            UiThemes.Restyle(UiThemes.Tools, look);
            Assert.That(UiThemes.Of(node), Is.SameAs(look));
            Assert.That(UiThemes.IndexOf(look), Is.EqualTo(UiThemes.IndexOf(UiThemes.Tools)));
        }
        finally
        {
            UiThemes.Restyle(UiThemes.Tools, UiThemes.Tools);
        }

        Assert.That(UiThemes.Of(node), Is.SameAs(UiThemes.Tools));
    }
}
