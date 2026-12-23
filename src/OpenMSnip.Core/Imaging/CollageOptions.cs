using System.Text.Json;
using System.Text.Json.Serialization;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

public enum CollageLayout { Horizontal, Vertical, Grid }
public enum CollageFit { Uniform, Center, Start }
public enum CollageGradient { Aurora, Sunset, Mint, Dawn, Obsidian }
/// <summary>"Compare" names the first picture "Before" and the last one "After" and counts those between them.</summary>
public enum CollageBadge { None, Numbers, Letters, Compare }

/// <summary>What is behind the pictures of a collage.</summary>
[JsonConverter(typeof(CollageBackgroundConverter))]
public closed record CollageBackground
{
    public sealed record Solid(Rgb Color) : CollageBackground;
    public sealed record Gradient(CollageGradient Colors) : CollageBackground;
    public sealed record Transparent : CollageBackground;

    public static readonly CollageBackground LightGray = new Solid(new(244, 246, 250)), White = new Solid(new(255, 255, 255)), Dark = new Solid(new(24, 26, 32)), None = new Transparent();

    /// <summary>White outlines and writing are used on it.</summary>
    public bool IsDark => this switch
    {
        Solid s => s.Color.Luma < 0.42 * 255,
        Gradient g => g.Colors != CollageGradient.Dawn,
        Transparent => false,
    };

    /// <summary>The colors of a gradient from the upper left to the lower right corner.</summary>
    public static GradientStop[] Stops(CollageGradient colors)
    {
        (float R, float G, float B)[] c = colors switch
        {
            CollageGradient.Sunset => [(.95f, .36f, .46f), (.98f, .54f, .32f), (.96f, .74f, .34f)],
            CollageGradient.Mint => [(.06f, .66f, .56f), (.10f, .64f, .84f), (.28f, .46f, .92f)],
            CollageGradient.Dawn => [(.98f, .88f, .86f), (.89f, .87f, .98f), (.84f, .93f, .99f)],
            CollageGradient.Obsidian => [(.08f, .10f, .15f), (.13f, .19f, .30f), (.18f, .15f, .28f)],
            _ => [(.34f, .33f, .88f), (.16f, .62f, .94f), (.60f, .45f, .95f)],
        };
        return [new(0, new Color(c[0].R, c[0].G, c[0].B)), new(0.52f, new Color(c[1].R, c[1].G, c[1].B)), new(1, new Color(c[2].R, c[2].G, c[2].B))];
    }
}

/// <summary>A background is one short text in the settings: "#F4F6FA", "aurora" or "transparent".</summary>
public sealed class CollageBackgroundConverter : JsonConverter<CollageBackground>
{
    public override CollageBackground? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String) throw new JsonException("A background is a text.");
        var text = reader.GetString();
        if (ColorFormats.TryParse(text, out var color)) return new CollageBackground.Solid(color);
        // The last four names were written by version 0.1.0, which kept the colors of the gradient in a setting of its own.
        return text?.ToLowerInvariant() switch
        {
            "transparent" => CollageBackground.None,
            "lightgray" => CollageBackground.LightGray, "white" => CollageBackground.White, "dark" => CollageBackground.Dark, "gradient" => new CollageBackground.Gradient(CollageGradient.Aurora),
            _ => Enum.TryParse<CollageGradient>(text, ignoreCase: true, out var colors) && Enum.IsDefined(colors) ? new CollageBackground.Gradient(colors) : throw new JsonException($"Unknown background {text}"),
        };
    }

    public override void Write(Utf8JsonWriter writer, CollageBackground value, JsonSerializerOptions options) => writer.WriteStringValue(value switch
    {
        CollageBackground.Solid s => s.Color.Format(ColorCopyFormat.Hex),
        CollageBackground.Gradient g => g.Colors.ToString().ToLowerInvariant(),
        CollageBackground.Transparent => "transparent",
    });
}

/// <summary>Space between the pictures, border around them and rounding of their corners, in pixels.</summary>
public readonly record struct CollageSpacing(int Gap, int Padding, int Corner)
{
    public static readonly CollageSpacing Flush = new(0, 0, 0), Medium = new(24, 32, 14), Show = new(28, 48, 18);
}

/// <summary>How several pictures are joined. Sizes are pixels of the result.</summary>
public sealed record CollageOptions
{
    public const int MaxGap = 80, MaxPadding = 120, MaxCorner = 60, MinPercent = 25, MaxPercent = 200;

    public CollageLayout Layout { get; init; } = CollageLayout.Horizontal;
    public CollageFit Fit { get; init; } = CollageFit.Uniform;
    public CollageBackground Background { get; init; } = CollageBackground.LightGray;
    /// <summary>Version 0.1.0 kept the colors of the gradient here. It is only read.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public BackdropStyle? Gradient { get; init; }
    public BackdropAspect Aspect { get; init; } = BackdropAspect.Auto;
    public CollageBadge Badge { get; init; }
    public int Gap { get; init; } = CollageSpacing.Medium.Gap;
    public int Padding { get; init; } = CollageSpacing.Medium.Padding;
    public int Corner { get; init; } = CollageSpacing.Medium.Corner;
    /// <summary>A soft shadow below each picture.</summary>
    public bool Shadow { get; init; } = true;
    /// <summary>0 chooses a nearly square grid.</summary>
    public int Columns { get; init; }
    /// <summary>Size of the result; at 100 every picture keeps the pixels that its place gives it.</summary>
    public int Percent { get; init; } = 100;
    public WatermarkConfig Watermark { get; init; } = new();

    [JsonIgnore] public CollageSpacing Spacing { get => new(Gap, Padding, Corner); init => (Gap, Padding, Corner) = value; }

    /// <summary>Options from a file: every value in its range, and those of version 0.1.0 in their present form.</summary>
    public CollageOptions Checked() => this with
    {
        Background = (Background, Gradient) switch
        {
            (CollageBackground.Gradient, BackdropStyle.WarmSunset) => new CollageBackground.Gradient(CollageGradient.Sunset),
            (CollageBackground.Gradient, BackdropStyle.EmeraldMist) => new CollageBackground.Gradient(CollageGradient.Mint),
            (CollageBackground.Gradient, BackdropStyle.CleanStudio) => new CollageBackground.Gradient(CollageGradient.Dawn),
            (CollageBackground.Gradient, BackdropStyle.NoirCarbon) => new CollageBackground.Gradient(CollageGradient.Obsidian),
            _ => Background ?? CollageBackground.LightGray,
        },
        Gradient = null, Watermark = Watermark ?? new(), Columns = Math.Clamp(Columns, 0, 12), Percent = Math.Clamp(Percent, MinPercent, MaxPercent),
        Gap = Math.Clamp(Gap, 0, MaxGap), Padding = Math.Clamp(Padding, 0, MaxPadding), Corner = Math.Clamp(Corner, 0, MaxCorner),
    };
}
