using System.IO.Compression;

namespace SeekAndDecode.Core.Pixelmap;

/// <summary>
/// A PNG ready to be written: its size and how to write it to a stream (progress 0..1, cancellation between bands). The file exporter wraps it with the
/// temporary name, the free-space check and the cleanup (spec/55, spec/56), whatever it holds: a canvas, a projector crop or a blend mask.
/// </summary>
public sealed record PatternPng(int Width, int Height, Action<Stream, IProgress<double>?, CancellationToken> Write)
{
    /// <summary>The scene this PNG renders, when it renders one (not for a blend mask).</summary>
    public PatternScene? Scene { get; init; }

    /// <summary>The part of <see cref="Scene"/> it renders.</summary>
    public PatternView? View { get; init; }

    /// <summary>The whole scene at native resolution.</summary>
    public static PatternPng Of(PatternScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return Of(scene, PatternView.Native(scene));
    }

    /// <summary>One view of a scene at scale 1 (a projector crop, spec/56).</summary>
    public static PatternPng Of(PatternScene scene, PatternView view)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(view);
        return new PatternPng(view.Width, view.Height, (stream, progress, token) => PatternExporter.WritePng(scene, view, stream, CompressionLevel.Fastest, progress, token))
        {
            Scene = scene,
            View = view,
        };
    }
}
