namespace Xanadu.Model.Animation;

/// <summary>
/// A colour laid over everything one draw makes, by whoever draws it: the
/// colours are multiplied by <see cref="Modulate"/> (alpha included), then
/// mixed towards <see cref="Flash"/> by <see cref="FlashAmount"/>, as a hit
/// flashes the body white.
/// </summary>
public readonly record struct XifTint(Color Modulate, Color Flash, float FlashAmount)
{
    public static XifTint Plain => new(Colors.White, Colors.White, 0f);

    public static XifTint Faded(float alpha) => new(new Color(1f, 1f, 1f, alpha), Colors.White, 0f);

    public Color Apply(Color colour)
    {
        Color tinted = colour * Modulate;
        if (FlashAmount <= 0f)
            return tinted;
        float t = Math.Clamp(FlashAmount, 0f, 1f);
        return new Color(
            tinted.R + (Flash.R - tinted.R) * t,
            tinted.G + (Flash.G - tinted.G) * t,
            tinted.B + (Flash.B - tinted.B) * t,
            tinted.A);
    }
}
