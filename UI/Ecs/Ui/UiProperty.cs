using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A value on some component that can ease (<see cref="UiAnimate.To{T}"/>): how to read it, how to write it, and the
/// tag that says it moved. Anything with a component is animatable by declaring one, in any module:
/// <code>
/// static readonly UiProperty&lt;float&gt; Gap = UiProperty.Of&lt;UiContainer, float&gt;("gap",
///     static (in UiContainer c) => c.Spacing, static (ref UiContainer c, float v) => c.Spacing = v, layout: true);
/// </code>
/// Values are packed into a <see cref="Vector4"/>: a float, a <see cref="Vector2"/> or a <see cref="Color"/>.
/// Declare it once and keep it: the instance is what names it.
/// <para>
/// Animation never changes what layout reads. A property layout does read says so (<c>layout: true</c>), and then
/// only animates on a node out of its parent's flow (<see cref="LayoutIgnore"/>), which can push nothing around.
/// </para>
/// </summary>
public abstract class UiProperty
{
    public delegate T Getter<TComponent, out T>(in TComponent component);

    public delegate void Setter<TComponent, in T>(ref TComponent component, T value);

    private protected UiProperty(string name, bool layout)
    {
        Name = name;
        ReadByLayout = layout;
        if (!Declared.TryAdd(name, this))
            throw new ArgumentException($"A property called {name} is declared already.");
    }

    /// <summary>Every property declared so far, by name: what a clip's field can key.</summary>
    private static readonly Dictionary<string, UiProperty> Declared = [];

    /// <summary>
    /// Sets one number of the property <paramref name="field"/> names: the property itself for a float, else
    /// <c>name.x</c> / <c>.y</c> of a vector or <c>name.r</c> / <c>.g</c> / <c>.b</c> / <c>.a</c> of a colour.
    /// </summary>
    internal static void SetNamed(Entity entity, string field, float value, CommandBuffer buffer)
    {
        int part = 0;
        string name = field;
        if (field.Length > 2 && field[^2] == '.')
        {
            part = field[^1] switch { 'x' or 'r' => 0, 'y' or 'g' => 1, 'b' => 2, 'a' => 3, _ => 0 };
            name = field[..^2];
        }

        if (!Declared.TryGetValue(name, out UiProperty? property))
            throw new ArgumentException($"No UI property is called {name} (keyed as {field}).");

        property.RequireAnimatable(entity);
        if (property.TryRead(entity, out Vector4 now))
        {
            now[part] = value;
            property.Write(entity, now, buffer);
        }
    }

    public string Name { get; }

    public bool ReadByLayout { get; }

    /// <summary>Throws when animating the property here would move the layout.</summary>
    internal void RequireAnimatable(Entity entity)
    {
        if (ReadByLayout && !entity.Tags.Has<LayoutIgnore>())
        {
            throw new InvalidOperationException(
                $"{Name} is read by layout: animate it only on a node out of the flow, or move the node with a UiMotion or tween.");
        }
    }

    /// <summary>The value now; false when the entity has no such component.</summary>
    internal abstract bool TryRead(Entity entity, out Vector4 value);

    /// <summary>Writes the value and tags the entity through <paramref name="buffer"/>; nothing when it has no such component.</summary>
    internal abstract void Write(Entity entity, Vector4 value, CommandBuffer buffer);

    /// <summary>A property of <typeparamref name="TComponent"/>, raising <typeparamref name="TTag"/> when written.</summary>
    public static UiProperty<T> Of<TComponent, T, TTag>(
        string name, Getter<TComponent, T> get, Setter<TComponent, T> set, bool layout = false)
        where TComponent : struct, IComponent
        where T : unmanaged
        where TTag : struct, ITag =>
        new Field<TComponent, T, TTag>(name, get, set, layout);

    /// <summary>A property that only needs redrawing (<see cref="Dirty"/>) when written.</summary>
    public static UiProperty<T> Of<TComponent, T>(
        string name, Getter<TComponent, T> get, Setter<TComponent, T> set, bool layout = false)
        where TComponent : struct, IComponent
        where T : unmanaged =>
        new Field<TComponent, T, Dirty>(name, get, set, layout);

    private sealed class Field<TComponent, T, TTag>(
        string name, Getter<TComponent, T> get, Setter<TComponent, T> set, bool layout)
        : UiProperty<T>(name, layout)
        where TComponent : struct, IComponent
        where T : unmanaged
        where TTag : struct, ITag
    {
        internal override bool TryRead(Entity entity, out Vector4 value)
        {
            bool has = entity.HasComponent<TComponent>();
            value = has ? Pack(get(in entity.GetComponent<TComponent>())) : default;
            return has;
        }

        internal override void Write(Entity entity, Vector4 value, CommandBuffer buffer)
        {
            if (!entity.HasComponent<TComponent>())
                return;

            ref TComponent component = ref entity.GetComponent<TComponent>();
            if (Pack(get(in component)) == value)
                return;

            set(ref component, Unpack(value));
            buffer.AddTag<TTag>(entity.Id);
        }
    }
}

/// <summary>A <see cref="UiProperty"/> holding a <typeparamref name="T"/>.</summary>
public abstract class UiProperty<T> : UiProperty
    where T : unmanaged
{
    private protected UiProperty(string name, bool layout) : base(name, layout)
    {
        if (typeof(T) != typeof(float) && typeof(T) != typeof(Vector2) && typeof(T) != typeof(Color))
            throw new NotSupportedException($"{name}: a property holds a float, a Vector2 or a Color, not {typeof(T).Name}.");
    }

    internal static Vector4 Pack(T value) => value switch
    {
        float f => new Vector4(f, 0, 0, 0),
        Vector2 v => new Vector4(v.X, v.Y, 0, 0),
        Color c => new Vector4(c.R, c.G, c.B, c.A),
        _ => default,
    };

    private protected static T Unpack(Vector4 v)
    {
        if (typeof(T) == typeof(float))
            return (T)(object)v.X;
        if (typeof(T) == typeof(Vector2))
            return (T)(object)new Vector2(v.X, v.Y);
        return (T)(object)new Color(v.X, v.Y, v.Z, v.W);
    }
}

/// <summary>The UI's own properties. A screen or tool declares its own the same way.</summary>
public static class UiProperties
{
    // Explicit, so the properties below are declared before anything looks one up by name.
    static UiProperties()
    {
    }

    internal static void Set(Entity entity, string field, float value, CommandBuffer buffer) =>
        UiProperty.SetNamed(entity, field, value, buffer);

    /// <summary>The place asked for, in the parent's space.</summary>
    public static readonly UiProperty<Vector2> Place = UiProperty.Of<Position, Vector2, Moved>(
        "place", static (in Position p) => p.Value, static (ref Position p, Vector2 v) => p.Value = v, layout: true);

    /// <summary>The size asked for, the box staying centred on its place.</summary>
    public static readonly UiProperty<Vector2> Size = UiProperty.Of<Rectangle, Vector2>(
        "size", static (in Rectangle r) => r.Bounds.Size, static (ref Rectangle r, Vector2 v) => r.Bounds = new Rect2(-v / 2, v), layout: true);

    /// <summary>A label's own colour; a themed label takes its role's instead.</summary>
    public static readonly UiProperty<Color> TextColour = UiProperty.Of<TextStyle, Color>(
        "text colour", static (in TextStyle s) => s.Color, static (ref TextStyle s, Color v) => s.Color = v);

    public static readonly UiProperty<Color> ShapeFill = UiProperty.Of<UiShape, Color>(
        "shape fill", static (in UiShape s) => s.Fill, static (ref UiShape s, Color v) => s.Fill = v);

    public static readonly UiProperty<Color> ShapeStroke = UiProperty.Of<UiShape, Color>(
        "shape stroke", static (in UiShape s) => s.Stroke, static (ref UiShape s, Color v) => s.Stroke = v);

    public static readonly UiProperty<float> ShapeStrokeWidth = UiProperty.Of<UiShape, float>(
        "shape stroke width", static (in UiShape s) => s.StrokeWidth, static (ref UiShape s, float v) => s.StrokeWidth = v);
}
