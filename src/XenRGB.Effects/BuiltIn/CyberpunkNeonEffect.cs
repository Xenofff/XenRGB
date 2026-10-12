using System;
using System.Collections.Generic;
using XenRGB.SDK;

namespace XenRGB.Effects.BuiltIn;

/// <summary>
/// Futuristic dual-tone cyberpunk aesthetic with electric cyan and hot magenta neon light waves.
/// </summary>
public sealed class CyberpunkNeonEffect : EffectBase
{
    public override string Id => "cyberpunk-neon";
    public override string Name => "Cyberpunk Neon";
    public override string Description => "Electric neon cyan and hot magenta dual-tone cyberpunk light waves.";

    public override EffectManifest Manifest { get; } = new()
    {
        Id = "cyberpunk-neon",
        Name = "Cyberpunk Neon",
        Version = "1.0.0",
        Author = "XenRGB",
        Description = "Electric neon cyan and hot magenta dual-tone cyberpunk light waves.",
        Category = "Animated",
        DefaultParameters = new Dictionary<string, object>
        {
            ["speed"] = 1.2f,
            ["color_cyan"] = "#00F0FF",
            ["color_magenta"] = "#FF0090"
        }
    };

    public override IReadOnlyList<EffectParameter> Parameters { get; } = new List<EffectParameter>
    {
        EffectParameter.Float("speed", "Wave Speed", 1.2f, 0.1f, 5.0f, 0.1f, "Speed of the cyberpunk neon wave."),
        EffectParameter.Color("color_cyan", "Neon Cyan", RgbColor.FromHex("#00F0FF"), "Primary cyan neon color."),
        EffectParameter.Color("color_magenta", "Hot Magenta", RgbColor.FromHex("#FF0090"), "Secondary magenta neon color.")
    };

    public override RgbColor Evaluate(Point2D position, double time)
    {
        float speed = GetFloat("speed", 1.2f);
        var colCyan = GetColor("color_cyan", RgbColor.FromHex("#00F0FF"));
        var colMagenta = GetColor("color_magenta", RgbColor.FromHex("#FF0090"));

        // Diagonal wave progression
        float spatial = position.X * 0.7f + position.Y * 0.5f;
        float phase = (spatial - (float)time * speed * 0.2f);
        float wave = (MathF.Sin(phase * MathF.PI * 2f) + 1f) * 0.5f;

        // Contrast curve for sharp neon edges
        float neon = MathF.Pow(wave, 1.6f);

        // Dark obsidian base with cyan/magenta interpolation
        float r = (colCyan.R * (1f - neon) + colMagenta.R * neon) / 255f;
        float g = (colCyan.G * (1f - neon) + colMagenta.G * neon) / 255f;
        float b = (colCyan.B * (1f - neon) + colMagenta.B * neon) / 255f;

        // Subtle ambient deep violet underglow
        r = Math.Clamp(r * 0.9f + 0.08f, 0f, 1f);
        g = Math.Clamp(g * 0.9f + 0.01f, 0f, 1f);
        b = Math.Clamp(b * 0.9f + 0.15f, 0f, 1f);

        return new RgbColor((byte)(r * 255f), (byte)(g * 255f), (byte)(b * 255f));
    }

    public override RgbColor RenderPixel(float x, float y, EffectContext context)
    {
        return Evaluate(new Point2D(x, y), context.TotalTime);
    }
}
