using System;
using XenRGB.SDK;

public sealed class CyberpunkNeonEffect : EffectBase
{
    public override RgbColor Evaluate(Point2D position, double time)
    {
        float speed = GetFloat("speed", 1.2f);
        var colCyan = GetColor("color_cyan", RgbColor.FromHex("#00F0FF"));
        var colMagenta = GetColor("color_magenta", RgbColor.FromHex("#FF0090"));

        float spatial = position.X * 0.7f + position.Y * 0.5f;
        float phase = (spatial - (float)time * speed * 0.2f);
        float wave = (MathF.Sin(phase * MathF.PI * 2f) + 1f) * 0.5f;
        float neon = MathF.Pow(wave, 1.6f);

        float r = (colCyan.R * (1f - neon) + colMagenta.R * neon) / 255f;
        float g = (colCyan.G * (1f - neon) + colMagenta.G * neon) / 255f;
        float b = (colCyan.B * (1f - neon) + colMagenta.B * neon) / 255f;

        r = Math.Clamp(r * 0.9f + 0.08f, 0f, 1f);
        g = Math.Clamp(g * 0.9f + 0.01f, 0f, 1f);
        b = Math.Clamp(b * 0.9f + 0.15f, 0f, 1f);

        return new RgbColor((byte)(r * 255f), (byte)(g * 255f), (byte)(b * 255f));
    }
}
