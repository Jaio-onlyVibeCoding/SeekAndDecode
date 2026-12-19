using System.IO.Compression;

namespace SeekAndDecode.Core.Pixelmap;

/// <summary>Writes a scene as a PNG at native canvas resolution, a band of rows at a time (spec/55 "Export").</summary>
public static class PatternExporter
{
    /// <summary>Rows rendered at once: 64 rows of 16384 px are 4 MB.</summary>
    public const int BandRows = 64;

    /// <summary>
    /// Renders and writes the whole canvas to <paramref name="output"/> (not closed). Progress goes from 0 to 1.
    /// Cancellation stops between bands with <see cref="OperationCanceledException"/>; the caller deletes the partial file.
    /// </summary>
    public static void WritePng(PatternScene scene, Stream output, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        WritePng(scene, output, CompressionLevel.Fastest, progress, cancellationToken);

    /// <summary>As above, with a chosen compression level (Fastest is the default: measured in M5b).</summary>
    public static void WritePng(PatternScene scene, Stream output, CompressionLevel level, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        WritePng(scene, PatternView.Native(scene), output, level, progress, cancellationToken);
    }

    /// <summary>
    /// Writes one view of the scene (scale 1 and an offset: a part of the canvas, such as a projector crop of the Screen Builder, spec/56) at the view's size.
    /// </summary>
    public static void WritePng(PatternScene scene, PatternView view, Stream output, CompressionLevel level, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(output);
        var rasterizer = new PatternRasterizer(scene, view);
        var band = new uint[view.Width * BandRows];
        using var png = new PngStreamWriter(output, view.Width, view.Height, level, scene.Transparent);
        for (var y = 0; y < view.Height; y += BandRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rows = Math.Min(BandRows, view.Height - y);
            rasterizer.RenderRows(y, rows, band);
            png.WriteRows(band, rows);
            progress?.Report((double)(y + rows) / view.Height);
        }

        png.Finish();
    }
}
