using SeekAndDecode.Core.Frames;

namespace SeekAndDecode.Infrastructure.Frames;

/// <summary>One decoded frame: BGRA, straight alpha, rows without padding. <see cref="Seek"/> is how it was reached, so an export finds the same frame.</summary>
public sealed record DecodedFrame(double Time, PixelSize Size, byte[] Pixels, FrameSeek Seek);

public sealed record FrameOpenResult(IFrameSource? Source, string? Error);

/// <summary>Opens files for the Frame viewer (spec/50). Never throws for a file problem: the reason comes back in the result.</summary>
public interface IFrameService
{
    Task<FrameOpenResult> OpenAsync(string path, CancellationToken cancellationToken);
}

/// <summary>
/// The frames of one open file. Calls may come from any thread; requests are served one at a time, and a cancelled request
/// (a stale one: the user moved on) stops its work. Dispose ends every process it started.
/// </summary>
public interface IFrameSource : IDisposable
{
    string Path { get; }

    FrameSourceInfo Info { get; }

    /// <summary>
    /// Reads every frame timestamp (decision M4b-4: in the background, never waited for). Reports what is settled as it goes,
    /// returns the complete index; one that could not be read at all comes back complete and empty.
    /// </summary>
    Task<FrameIndex> ReadIndexAsync(IProgress<FrameIndex>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// The exact frame at a file time (the first frame from <paramref name="time"/> on, within <see cref="FrameIndex.MatchTolerance"/>), at a size.
    /// <paramref name="cacheFrom"/>: an earlier time from which frames are decoded and kept too, so that stepping back is quick.
    /// Past the end of the file: the last frame. Null when the file cannot be decoded.
    /// </summary>
    Task<DecodedFrame?> GetFrameAsync(double time, double? cacheFrom, PixelSize size, CancellationToken cancellationToken);

    /// <summary>A fast approximate frame near a time (the keyframe before it), for the timeline while dragging. Null when it cannot be decoded.</summary>
    Task<DecodedFrame?> GetPreviewAsync(double time, PixelSize size, CancellationToken cancellationToken);
}

/// <summary>One side of a PNG export: the file, its frame and how it was reached.</summary>
public sealed record FrameExportSide(string Path, FrameSourceInfo Info, int FrameNumber, double FrameTime, FrameSeek Seek);

/// <summary>
/// What to write (spec/50). <see cref="FrameExportKind.OneFile"/> writes A only; composites need B. <see cref="Size"/>: the custom resolution, null for the source size.
/// <see cref="AlphaMask"/>: the alpha alone as grey, as the Alpha mask view shows it (decision M4b-15).
/// </summary>
public sealed record FrameExportRequest(FrameExportKind Kind, FrameExportSide A, FrameExportSide? B, string Folder, PixelSize? Size, bool AlphaMask = false);

public sealed record FrameExportResult(string? File, string? Error)
{
    public bool Succeeded => File is not null && Error is null;
}

/// <summary>Writes PNG frames, never overwriting anything and never touching the source (spec/50). Never throws for a file problem.</summary>
public interface IFrameExporter
{
    /// <summary>The folder exists and a file can be created in it.</summary>
    Task<bool> CanWriteAsync(string folder, CancellationToken cancellationToken);

    Task<FrameExportResult> ExportAsync(FrameExportRequest request, CancellationToken cancellationToken);
}
