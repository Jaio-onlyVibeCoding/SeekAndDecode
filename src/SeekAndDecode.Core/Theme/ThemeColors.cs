namespace SeekAndDecode.Core.Theme;

/// <summary>Named preset colour of the Settings palette (spec/25).</summary>
public sealed record ThemePreset(string Name, Rgb Color);

/// <summary>Theme colour presets and fallback (spec/25, DECISIONS 2026-11-03).</summary>
public static class ThemeColors
{
    /// <summary>Used when the Windows accent colour cannot be read, and for invalid stored values.</summary>
    public static readonly Rgb Fallback = new(0xB7, 0x41, 0x0E);

    public static IReadOnlyList<ThemePreset> Presets { get; } =
    [
        new("Rust", new Rgb(0xB7, 0x41, 0x0E)),
        new("Copper", new Rgb(0xB8, 0x73, 0x33)),
        new("Amber", new Rgb(0xD4, 0xA0, 0x17)),
        new("Olive", new Rgb(0x70, 0x82, 0x38)),
        new("Forest", new Rgb(0x2E, 0x6B, 0x3F)),
        new("Teal", new Rgb(0x1F, 0x7A, 0x7A)),
        new("Steel blue", new Rgb(0x46, 0x82, 0xB4)),
        new("Navy", new Rgb(0x1F, 0x3A, 0x93)),
        new("Indigo", new Rgb(0x4B, 0x3F, 0x8C)),
        new("Plum", new Rgb(0x7D, 0x3C, 0x6B)),
        new("Crimson", new Rgb(0x9E, 0x1B, 0x32)),
        new("Graphite", new Rgb(0x6B, 0x6B, 0x6B)),
    ];
}
