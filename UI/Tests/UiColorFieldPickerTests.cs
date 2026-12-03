using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Tests.Support.Fakes;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Layout;
using Xanadu.Ui.Systems.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class UiColorFieldPickerTests
{
    private EntityStore _store = null!;
    private SystemRoot _root = null!;
    private FakePointerInput _pointer = null!;
    private Entity _field;
    private Entity _picker;

    [SetUp]
    public void SetUp()
    {
        _store = new EntityStore();
        _pointer = new FakePointerInput();
        UiBuilder ui = UiBuilder.Begin(_store, new FakeVisualRidFactory()).Layer(0);
        ui.Container(new Vector2(400, 400), new Vector2(300, 400), StackDirection.Vertical);
        _field = UiNode.Wrap(ui.Current, ui.Visuals).ColorField("COLOUR", 252, "tip").Entity;
        _picker = _field.GetComponent<UiColorField>().Picker;
        _root = new SystemRoot(_store);
        _root.Add(new UiColorPickerSystem(_pointer));
        _root.Add(new UiColorFieldSystem());

        // Lay the picker out before any test points at its square.
        Frame(new Vector2(-1000, -1000), false);
    }

    /// <summary>The centre of the picker's square, as laid out.</summary>
    private Vector2 Square
    {
        get
        {
            Entity square = _picker.GetComponent<UiColorPicker>().Square;
            return UiTransform.WorldPosition(square, square.GetComponent<Position>().Value);
        }
    }

    private void Frame(Vector2 at, bool pressed)
    {
        _pointer.Current = new PointerInput(at, pressed);
        _root.Update(new UpdateTick(1f / 60f, 0));
    }

    [Test]
    public void AFieldHasAPickerWithoutItsOwnSwatchOrHex()
    {
        UiColorPicker picker = _picker.GetComponent<UiColorPicker>();
        Assert.That(picker.Swatch.IsNull, Is.True);
        Assert.That(picker.Hex.IsNull, Is.True);
        Assert.That(picker.Alpha.IsNull, Is.False);
    }

    [Test]
    public void AClickThatChangesNothingCommitsNothing()
    {
        // Top right of the square at hue 0 is pure red, which is what the field holds.
        UiColorField.Show(_field, Colors.Red);
        Frame(new Vector2(-1000, -1000), false);
        Vector2 corner = Square + new Vector2(60, -60);

        Frame(corner, true);
        Frame(corner, false);

        Assert.That(UiColorField.TakeCommit(_field, out _), Is.False);
    }

    [Test]
    public void ThePickerFollowsTheColourItIsShown()
    {
        UiColorField.Show(_field, new Color("#00ff00"));
        Frame(new Vector2(-1000, -1000), false);

        Assert.That(_picker.GetComponent<UiColorPicker>().Color.IsEqualApprox(new Color("#00ff00")), Is.True);
    }

    [Test]
    public void ColorFieldPickerWidensToMatchTheFieldWidth()
    {
        UiColorPicker picker = _picker.GetComponent<UiColorPicker>();
        float squareWidth = picker.Square.GetComponent<Rectangle>().Bounds.Size.X;
        float alphaWidth = picker.Alpha.GetComponent<Rectangle>().Bounds.Size.X;
        float hueWidth = picker.HueBar.GetComponent<Rectangle>().Bounds.Size.X;

        Assert.That(squareWidth, Is.EqualTo(alphaWidth));
        Assert.That(squareWidth + ColorPickerLayout.Gap + hueWidth, Is.EqualTo(252f).Within(0.01f));
    }

    [Test]
    public void ValueFieldColorPickerWidensToMatchTheRgbaRow()
    {
        UiNode layer = UiNode.Layer(_store, default, 0, new FakeVisualRidFactory());
        UiNode valueField = layer.ValueField("TINT", UiValueShape.Parse("colour")!.Value, [1f, 0.5f, 0.25f, 1f], width: 320f);
        UiValueField state = valueField.Entity.GetComponent<UiValueField>();
        UiColorPicker picker = state.Picker.GetComponent<UiColorPicker>();

        float squareWidth = picker.Square.GetComponent<Rectangle>().Bounds.Size.X;
        float alphaWidth = picker.Alpha.GetComponent<Rectangle>().Bounds.Size.X;
        float hueWidth = picker.HueBar.GetComponent<Rectangle>().Bounds.Size.X;
        float slotWidth = state.Slots[0].GetComponent<Rectangle>().Bounds.Size.X;
        // 4 columns of (12 letter + 4 gap + slotWidth) + 3 gaps of 4 between columns.
        float rgbaRowWidth = 4 * (12f + 4f + slotWidth) + 3 * 4f;

        Assert.That(squareWidth, Is.EqualTo(alphaWidth));
        Assert.That(squareWidth + ColorPickerLayout.Gap + hueWidth, Is.EqualTo(rgbaRowWidth).Within(0.01f));
    }

}
