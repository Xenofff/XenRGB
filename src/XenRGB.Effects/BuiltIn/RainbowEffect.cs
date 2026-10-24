using System.Collections.Generic;
using XenRGB.SDK;

namespace XenRGB.Effects.BuiltIn;

/// <summary>
/// A smooth continuous spectral rainbow animation sweeping diagonally across the spatial canvas.
/// Every spatial coordinate receives an individual progressive hue.
/// </summary>
public sealed class RainbowEffect : EffectBase
{
    public override string Id => "rainbow";
    public override string Name => "Rainbow";
    public override string Description => "A smooth, continuous spectral rainbow animation flowing across all devices.";

    public override EffectManifest Manifest { get; } = new()
    {
        Id = "rainbow",
        Name = "Rainbow",
        Version = "2.1.0",
        Author = "XenRGB",
        Description = "A smooth, continuous spectral rainbow animation flowing across all devices.",
        Category = "Animated",
        DefaultParameters = new Dictionary<string, object>
        {
            ["speed"] = 1.0f,
            ["palette"] = 0f
        }
    };

    public override IReadOnlyList<EffectParameter> Parameters { get; } = new List<EffectParameter>
    {
        EffectParameter.Float("speed", "Speed", 1.0f, 0.1f, 5.0f, 0.1f, "Speed of the color cycle."),
        EffectParameter.Float("palette", "Color Gamma", 0f, 0f, 4f, 1f, "Color scheme: 0=Rainbow (Full RGB), 1=Purple & Pink, 2=Neon & Cyan, 3=Sunset Glow, 4=Deep Ocean")
    };

    public override RgbColor Evaluate(Point2D position, double time)
    {
        float speed = GetFloat("speed", 1.0f);
        float palette = GetFloat("palette", 0f);

        // Determine if coordinate is in the motherboard / fan area or keyboard area
        // On canvas, Motherboard placement is X ≈ 0.78, Y ≈ 0.48 with fan ring center around (0.808, 0.48)
        bool isFanArea = position.X > 0.62f;

        float cyclePhase;
        if (isFanArea)
        {
            // Circular rotational angle around the fan center
            float centerX = 0.808f;
            float centerY = 0.48f;
            float dx = (position.X - centerX) / 0.35f;
            float dy = (position.Y - centerY) / 0.65f;

            // Angle normalized to [0, 1) starting from top (0 at top, clockwise)
            float angle = (System.MathF.Atan2(dy, dx) / (2f * System.MathF.PI) + 0.25f) % 1.0f;
            if (angle < 0f) angle += 1.0f;

            // Noticeably slower rotational speed on fans (keyboard runs at 0.35f; fans run at ~0.10f)
            float fanTime = (float)time * speed * 0.10f;

            // After each complete revolution, the whole circle has naturally progressed to the adjacent hue
            cyclePhase = ((angle - fanTime) % 1.0f + 1.0f) % 1.0f;
        }
        else
        {
            // Standard smooth diagonal wave for keyboard / desk strips
            float spatialProgress = position.X * 1.8f + position.Y * 1.2f;
            float timeOffset = (float)time * speed * 0.35f;
            cyclePhase = ((spatialProgress - timeOffset) % 1.0f + 1.0f) % 1.0f;
        }

        return MapColorByPalette(cyclePhase, palette);
    }

    private static RgbColor MapColorByPalette(float phase, float paletteIndex)
    {
        int palette = (int)System.MathF.Round(paletteIndex);

        return palette switch
        {
            // 1: Purple - Pink / Pastel (260° to 345°)
            1 => MapPaletteHsv(phase, 260f, 345f, 0.95f, 1.0f),

            // 2: Cyber / Neon / Cyan-Magenta (170° to 310°)
            2 => MapPaletteHsv(phase, 170f, 310f, 1.0f, 1.0f),

            // 3: Sunset Glow (Red -> Orange -> Gold: -15° to 55°)
            3 => MapPaletteHsv(phase, -15f, 55f, 1.0f, 1.0f),

            // 4: Deep Ocean (Cyan -> Azure -> Deep Blue: 175° to 245°)
            4 => MapPaletteHsv(phase, 175f, 245f, 1.0f, 1.0f),

            // 0 (Default): Full Spectrum RGB Rainbow (0° to 360°)
            _ => RgbColor.FromHsv(phase * 360f, 1.0f, 1.0f)
        };
    }

    private static RgbColor MapPaletteHsv(float phase, float minHue, float maxHue, float sat, float val)
    {
        // Smooth ping-pong or continuous transition within the chosen hue band
        float t = (System.MathF.Sin(phase * 2f * System.MathF.PI) + 1f) * 0.5f;
        float hue = minHue + t * (maxHue - minHue);
        if (hue < 0f) hue += 360f;
        if (hue >= 360f) hue -= 360f;
        return RgbColor.FromHsv(hue, sat, val);
    }

    public override RgbColor RenderPixel(float x, float y, EffectContext context)
    {
        return Evaluate(new Point2D(x, y), context.TotalTime);
    }
}
