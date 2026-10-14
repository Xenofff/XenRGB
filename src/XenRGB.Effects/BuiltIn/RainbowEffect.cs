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
        Version = "2.0.0",
        Author = "XenRGB",
        Description = "A smooth, continuous spectral rainbow animation flowing across all devices.",
        Category = "Animated",
        DefaultParameters = new Dictionary<string, object>
        {
            ["speed"] = 1.0f
        }
    };

    public override IReadOnlyList<EffectParameter> Parameters { get; } = new List<EffectParameter>
    {
        EffectParameter.Float("speed", "Speed", 1.0f, 0.1f, 5.0f, 0.1f, "Speed of the spectral color cycle.")
    };

    public override RgbColor Evaluate(Point2D position, double time)
    {
        float speed = GetFloat("speed", 1.0f);

        // High-definition spatial wave across canvas
        // Scaled to provide rich color separation both across whole setup and around individual fan rings
        float spatialProgress = position.X * 1.8f + position.Y * 1.2f;
        float timeOffset = (float)time * speed * 0.35f;

        float hue = ((spatialProgress - timeOffset) % 1.0f + 1.0f) % 1.0f * 360f;
        return RgbColor.FromHsv(hue, 1.0f, 1.0f);
    }

    public override RgbColor RenderPixel(float x, float y, EffectContext context)
    {
        return Evaluate(new Point2D(x, y), context.TotalTime);
    }
}
