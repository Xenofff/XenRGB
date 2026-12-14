using System;
using System.Collections.Generic;
using XenRGB.SDK;

namespace XenRGB.Effects.BuiltIn;

/// <summary>
/// Festive New Year lighting effect in rich crimson-red and emerald-green tones
/// with drifting bokeh ornaments and twinkling warm-gold garland lights.
/// </summary>
public sealed class NewYearEffect : EffectBase
{
    public override string Id => "new-year";
    public override string Name => "New Year";
    public override string Description => "Festive red and green flowing ribbons with drifting bokeh glows and twinkling garland lights.";

    public override EffectManifest Manifest { get; } = new()
    {
        Id = "new-year",
        Name = "New Year",
        Version = "1.0.0",
        Author = "XenRGB",
        Description = "Festive red and green flowing ribbons with drifting bokeh glows and twinkling garland lights.",
        Category = "Animated",
        DefaultParameters = new Dictionary<string, object>
        {
            ["red_color"] = "#FF1428",
            ["green_color"] = "#00E650",
            ["sparkle_color"] = "#FFD766",
            ["bg_color"] = "#051A0C",
            ["speed"] = 1.0f,
            ["sparkle_intensity"] = 0.75f
        }
    };

    public override IReadOnlyList<EffectParameter> Parameters { get; } = new List<EffectParameter>
    {
        EffectParameter.Color("red_color", "Festive Red", RgbColor.FromHex("#FF1428"), "Primary crimson red holiday tone."),
        EffectParameter.Color("green_color", "Pine Green", RgbColor.FromHex("#00E650"), "Primary emerald pine green holiday tone."),
        EffectParameter.Color("sparkle_color", "Garland Sparkle", RgbColor.FromHex("#FFD766"), "Warm golden twinkle color for garland lights."),
        EffectParameter.Color("bg_color", "Deep Pine Base", RgbColor.FromHex("#051A0C"), "Dark evergreen background base color."),
        EffectParameter.Float("speed", "Speed", 1.0f, 0.1f, 4.0f, 0.05f, "Animation speed multiplier."),
        EffectParameter.Float("sparkle_intensity", "Garland Twinkle", 0.75f, 0.0f, 1.0f, 0.05f, "Brightness of twinkling garland lights.")
    };

    public override RgbColor Evaluate(Point2D position, double time)
    {
        var redColor = GetColor("red_color", RgbColor.FromHex("#FF1428"));
        var greenColor = GetColor("green_color", RgbColor.FromHex("#00E650"));
        var sparkleColor = GetColor("sparkle_color", RgbColor.FromHex("#FFD766"));
        var bgColor = GetColor("bg_color", RgbColor.FromHex("#051A0C"));
        float speed = GetFloat("speed", 1.0f);
        float sparkleIntensity = Math.Clamp(GetFloat("sparkle_intensity", 0.75f), 0f, 1f);

        float t = (float)time * speed;
        float x = Math.Clamp(position.X, 0f, 1f);
        float y = Math.Clamp(position.Y, 0f, 1f);

        // 1. Flowing red & green holiday ribbons
        float wave1 = MathF.Sin((x * 2.2f + y * 1.4f - t * 0.42f) * MathF.PI);
        float wave2 = MathF.Cos((x * 1.3f - y * 2.1f + t * 0.31f) * MathF.PI);

        float rgMix = 0.5f + 0.5f * MathF.Sin((wave1 + wave2) * 1.15f);
        float ribbonEnergy = MathF.Pow(0.5f + 0.5f * MathF.Cos((wave1 - wave2) * 1.2f), 1.3f);

        var ribbonColor = RgbColor.Lerp(redColor, greenColor, rgMix);
        var current = RgbColor.Lerp(bgColor, ribbonColor, 0.35f + 0.65f * ribbonEnergy);

        // 2. Soft drifting festive bokeh orbs (alternating red & green)
        const int orbCount = 6;
        for (int i = 0; i < orbCount; i++)
        {
            float fi = i;
            float orbX = 0.5f + 0.42f * MathF.Sin(t * (0.37f + fi * 0.07f) + fi * 1.9f);
            float orbY = 0.5f + 0.40f * MathF.Cos(t * (0.29f + fi * 0.06f) + fi * 2.7f);
            float radius = 0.16f + 0.04f * MathF.Sin(t * 0.8f + fi);

            float dx = x - orbX;
            float dy = y - orbY;
            float distSq = dx * dx + dy * dy;
            float rSq = radius * radius;

            if (distSq < rSq)
            {
                float falloff = 1f - distSq / rSq;
                float alpha = 0.55f * (falloff * falloff);
                var orbColor = (i % 2 == 0) ? redColor : greenColor;
                current = RgbColor.Lerp(current, orbColor, alpha);
            }
        }

        // 3. Deterministic twinkling garland lights (warm gold sparks)
        if (sparkleIntensity > 0.001f)
        {
            int cellX = (int)(x * 40f);
            int cellY = (int)(y * 25f);
            int hash = (cellX * 73856093) ^ (cellY * 19349663);
            float phase = ((hash & 0xFFFF) / 65535f) * MathF.PI * 2f;
            float freq = 0.8f + (((hash >> 16) & 0x7FFF) / 32767f) * 0.9f;

            float pulse = MathF.Sin(t * 2.6f * freq + phase);
            if (pulse > 0.72f)
            {
                float norm = (pulse - 0.72f) / 0.28f;
                float twinkle = norm * norm * sparkleIntensity;
                current = RgbColor.Lerp(current, sparkleColor, Math.Clamp(twinkle, 0f, 1f));
            }
        }

        return current;
    }

    public override RgbColor RenderPixel(float x, float y, EffectContext context)
    {
        return Evaluate(new Point2D(x, y), context.TotalTime);
    }
}
