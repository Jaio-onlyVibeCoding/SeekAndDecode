using SeekAndDecode.Core.Theme;
using SkiaSharp;

namespace SeekAndDecode.App.Theme;

/// <summary>
/// Rasterises a <see cref="SidebarTile"/> into a small bitmap that repeats without a seam (spec/25). Pure CPU work with SkiaSharp (already shipped
/// with Avalonia.Skia); safe to call from a background thread. The caller owns the returned bitmap.
/// </summary>
internal static class SidebarArtRenderer
{
    /// <summary>A strange setting cannot ask for a huge bitmap.</summary>
    private const double MaxScale = 4;

    /// <summary>Painted at this size and reduced: faces smoothed one by one would show a seam where two of them touch.</summary>
    private const int Oversampling = 2;

    /// <summary>
    /// How far a face can stick out of the tile, in units. The bitmap is painted with this margin, as Skia recomputes an edge that it cuts at the side
    /// of a bitmap, and the same edge somewhere else would then come out slightly different.
    /// </summary>
    private const double FaceReach = 4;

    private const int CancellationCheckInterval = 256;

    /// <summary>The 8-bit look (user 2026-11-17, proposal A): the tile is drawn with pixels of this many DIP.</summary>
    internal const double ArtPixelDip = 4;

    /// <summary>The tile in art pixels: 208 x 360 DIP at 4 DIP a pixel. Half of it is still a whole number of pixels, so it repeats also at half.</summary>
    internal const int ArtWidth = 52;

    internal const int ArtHeight = 90;

    /// <summary>A whole number of device pixels for each art pixel, so every art pixel is a sharp square at any scaling.</summary>
    public static int DevicePixelsPerArtPixel(double scale) =>
        Math.Max(1, (int)Math.Round(ArtPixelDip * Math.Min(scale, MaxScale), MidpointRounding.AwayFromZero));

    public static SKSizeI PixelSize(double scale)
    {
        var p = DevicePixelsPerArtPixel(scale);
        return new SKSizeI(ArtWidth * p, ArtHeight * p);
    }

    /// <summary>
    /// The 8-bit tile: the world painted smooth at one pixel for each art pixel, each pixel moved to the nearest of the three inks of the
    /// theme (no near-black: the darkest becomes the dark ink, spec/25 "little black"), then made bigger by a whole number with no smoothing.
    /// </summary>
    public static SKBitmap Render(SidebarTile tile, ThemeTones tones, double scale, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(tile);
        ArgumentNullException.ThrowIfNull(tones);
        if (!(scale > 0) || double.IsInfinity(scale))
        {
            throw new ArgumentOutOfRangeException(nameof(scale));
        }

        using var art = RenderSmooth(tile, tones, ArtWidth, ArtHeight, cancellation);
        Posterise(art, tones);
        cancellation.ThrowIfCancellationRequested();
        var p = DevicePixelsPerArtPixel(scale);
        var bitmap = NewBitmap(ArtWidth * p, ArtHeight * p);
        try
        {
            if (!art.ScalePixels(bitmap, new SKSamplingOptions(SKFilterMode.Nearest)))
            {
                throw new InvalidOperationException("Could not scale the sidebar artwork");
            }

            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>Each pixel becomes the nearest ink: dark, middle or light.</summary>
    private static void Posterise(SKBitmap art, ThemeTones tones)
    {
        SKColor[] inks = [ToSk(tones.InkDim), ToSk(tones.Ink), ToSk(tones.Highlight)];
        for (var y = 0; y < art.Height; y++)
        {
            for (var x = 0; x < art.Width; x++)
            {
                var c = art.GetPixel(x, y);
                var best = inks[0];
                var bestDistance = int.MaxValue;
                foreach (var ink in inks)
                {
                    var (r, g, b) = (c.Red - ink.Red, c.Green - ink.Green, c.Blue - ink.Blue);
                    var distance = (r * r) + (g * g) + (b * b);
                    if (distance < bestDistance)
                    {
                        (best, bestDistance) = (ink, distance);
                    }
                }

                art.SetPixel(x, y, best);
            }
        }
    }

    private static SKBitmap RenderSmooth(SidebarTile tile, ThemeTones tones, int width, int height, CancellationToken cancellation)
    {
        var size = new SKSizeI(width, height);
        var bitmap = NewBitmap(size.Width, size.Height);
        try
        {
            var (scaleX, scaleY) = ((double)size.Width * Oversampling / SidebarTile.Width, (double)size.Height * Oversampling / SidebarTile.Height);
            var margin = (int)Math.Ceiling(Math.Max(scaleX, scaleY) * FaceReach);
            using var painted = NewBitmap((size.Width * Oversampling) + (2 * margin), (size.Height * Oversampling) + (2 * margin));
            Paint(painted, tile, tones, scaleX, scaleY, margin, cancellation);
            using var large = new SKBitmap();
            if (!painted.ExtractSubset(large, SKRectI.Create(margin, margin, size.Width * Oversampling, size.Height * Oversampling))
                || !large.ScalePixels(bitmap, new SKSamplingOptions(SKFilterMode.Linear)))
            {
                throw new InvalidOperationException("Could not scale the sidebar artwork");
            }

            cancellation.ThrowIfCancellationRequested();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static SKBitmap NewBitmap(int width, int height)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (bitmap.GetPixels() == IntPtr.Zero)
        {
            bitmap.Dispose();
            throw new InvalidOperationException($"Could not allocate a {width}x{height} bitmap");
        }

        return bitmap;
    }

    /// <summary>All the faces as one list of triangles, painted in order: the list goes from the back to the front.</summary>
    private static void Paint(SKBitmap bitmap, SidebarTile tile, ThemeTones tones, double scaleX, double scaleY, int margin, CancellationToken cancellation)
    {
        var faces = tile.Faces;
        var positions = new SKPoint[faces.Count * 6];
        var colours = new SKColor[faces.Count * 6];
        for (var i = 0; i < faces.Count; i++)
        {
            if (i % CancellationCheckInterval == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            var face = faces[i];
            var (a, b, c, d) = (ToSk(face.A, scaleX, scaleY, margin), ToSk(face.B, scaleX, scaleY, margin), ToSk(face.C, scaleX, scaleY, margin), ToSk(face.D, scaleX, scaleY, margin));
            var at = i * 6;
            (positions[at], positions[at + 1], positions[at + 2]) = (a, b, c);
            (positions[at + 3], positions[at + 4], positions[at + 5]) = (a, c, d);
            colours.AsSpan(at, 6).Fill(ToSk(tones.FaceColour(face.Kind, face.Nearness)));
        }

        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(ToSk(tones.Base));
        using var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, positions, colours);
        using var paint = new SKPaint { IsAntialias = false, Color = SKColors.White };
        canvas.DrawVertices(vertices, SKBlendMode.Modulate, paint);
        canvas.Flush();
    }

    private static SKPoint ToSk(Point2 point, double scaleX, double scaleY, int margin) => new((float)((point.X * scaleX) + margin), (float)((point.Y * scaleY) + margin));

    private static SKColor ToSk(Rgb color) => new(color.R, color.G, color.B);
}
