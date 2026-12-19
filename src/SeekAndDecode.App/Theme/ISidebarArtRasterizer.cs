using SeekAndDecode.Core.Theme;
using SkiaSharp;

namespace SeekAndDecode.App.Theme;

/// <summary>Turns a seed, a render scaling and a theme colour into the device-pixel tile of the artwork (spec/25). Behind an interface so tests can fake it.</summary>
public interface ISidebarArtRasterizer
{
    /// <summary>Renders the tile; the caller owns the returned bitmap. May throw (the caller falls back to the plain sidebar).</summary>
    SKBitmap Render(ulong seed, double scale, Rgb color, CancellationToken cancellation);
}

/// <summary>The real rasteriser: tile generator + tone derivation + Skia renderer.</summary>
public sealed class SkiaSidebarArtRasterizer : ISidebarArtRasterizer
{
    public SKBitmap Render(ulong seed, double scale, Rgb color, CancellationToken cancellation)
    {
        var tile = SidebarTileGenerator.Generate(seed);
        cancellation.ThrowIfCancellationRequested();
        return SidebarArtRenderer.Render(tile, ThemeTones.Derive(color), scale, cancellation);
    }
}
