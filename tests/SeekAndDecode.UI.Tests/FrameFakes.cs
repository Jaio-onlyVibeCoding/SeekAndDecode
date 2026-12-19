using System.Collections.Concurrent;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Infrastructure.Frames;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// Synthetic files for the Frame viewer: 25 fps (30 or 50 when the name says "30fps" or "50fps"), frame i at i/rate s. Each frame has a colour gradient, a white bar along the top whose length
/// grows with the frame number, and (for names containing "alpha") alpha rising from left to right.
/// </summary>
internal sealed class FakeFrameService : IFrameService
{
    public const int DefaultFrames = 50;

    private readonly TaskCompletionSource _indexRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Frames of a file by name; <see cref="DefaultFrames"/> otherwise.</summary>
    public ConcurrentDictionary<string, int> FrameCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Displayed size by name; 160x90 otherwise.</summary>
    public ConcurrentDictionary<string, PixelSize> Sizes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ConcurrentQueue<string> Opened { get; } = new();

    /// <summary>Every frame asked for: file name, time, back-fill start.</summary>
    public ConcurrentQueue<(string Name, double Time, double? CacheFrom, PixelSize Size)> Requests { get; } = new();

    /// <summary>The index stops after its first 10 frames until <see cref="ReleaseIndex"/> (decision M4b-4).</summary>
    public bool HoldIndex { get; set; }

    public void ReleaseIndex() => _indexRelease.TrySetResult();

    private static double RateOf(string name) =>
        name.Contains("50fps", StringComparison.OrdinalIgnoreCase) ? 50 : name.Contains("30fps", StringComparison.OrdinalIgnoreCase) ? 30 : 25;

    public Task<FrameOpenResult> OpenAsync(string path, CancellationToken cancellationToken)
    {
        Opened.Enqueue(path);
        var name = Path.GetFileName(path);
        if (name.Contains("broken", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new FrameOpenResult(null, "This file cannot be read."));
        }

        var count = FrameCounts.TryGetValue(name, out var c) ? c : DefaultFrames;
        var size = Sizes.TryGetValue(name, out var s) ? s : new PixelSize(160, 90);
        var alpha = name.Contains("alpha", StringComparison.OrdinalIgnoreCase);
        var info = new FrameSourceInfo
        {
            CodedWidth = size.Width,
            CodedHeight = size.Height,
            HasAlpha = alpha,
            BitDepth = 8,
            StartTime = 0,
            DurationSeconds = count / RateOf(name),
            FrameRate = RateOf(name),
            IsImage = Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".tif",
        };
        return Task.FromResult(new FrameOpenResult(new FakeFrameSource(this, path, info, count), null));
    }

    private sealed class FakeFrameSource(FakeFrameService service, string path, FrameSourceInfo info, int count) : IFrameSource
    {
        public string Path { get; } = path;

        public FrameSourceInfo Info { get; } = info;

        private double Rate => Info.FrameRate ?? 25;

        private double TimeOf(int frame) => frame / Rate;

        public async Task<FrameIndex> ReadIndexAsync(IProgress<FrameIndex>? progress, CancellationToken cancellationToken)
        {
            var all = Enumerable.Range(0, count).Select(TimeOf).ToList();
            if (service.HoldIndex)
            {
                progress?.Report(new FrameIndex(all.Take(10).ToList(), false));
                await service._indexRelease.Task.WaitAsync(cancellationToken);
            }

            var index = new FrameIndex(all, true);
            progress?.Report(index);
            return index;
        }

        public Task<DecodedFrame?> GetFrameAsync(double time, double? cacheFrom, PixelSize size, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            service.Requests.Enqueue((System.IO.Path.GetFileName(Path), time, cacheFrom, size));
            var frame = Math.Clamp((int)Math.Ceiling((time - FrameIndex.MatchTolerance) * Rate), 0, count - 1);
            return Task.FromResult<DecodedFrame?>(Synthesize(frame, size));
        }

        public Task<DecodedFrame?> GetPreviewAsync(double time, PixelSize size, CancellationToken cancellationToken)
        {
            // The keyframe before: every 10th frame.
            var frame = Math.Clamp((int)Math.Floor(time * Rate) / 10 * 10, 0, count - 1);
            return Task.FromResult<DecodedFrame?>(Synthesize(frame, size));
        }

        private DecodedFrame Synthesize(int frame, PixelSize size)
        {
            var pixels = new byte[size.Bytes];
            var bar = (int)Math.Round((frame + 1.0) / count * size.Width);
            var alpha = Info.HasAlpha == true;
            for (var y = 0; y < size.Height; y++)
            {
                for (var x = 0; x < size.Width; x++)
                {
                    var i = ((y * size.Width) + x) * 4;
                    var inBar = y < Math.Max(2, size.Height / 10) && x < bar;
                    pixels[i] = inBar ? (byte)255 : (byte)(x * 255 / Math.Max(1, size.Width - 1));
                    pixels[i + 1] = inBar ? (byte)255 : (byte)(y * 255 / Math.Max(1, size.Height - 1));
                    pixels[i + 2] = inBar ? (byte)255 : (byte)96;
                    pixels[i + 3] = alpha ? (byte)(x * 255 / Math.Max(1, size.Width - 1)) : (byte)255;
                }
            }

            return new DecodedFrame(TimeOf(frame), size, pixels, FrameSeek.To(TimeOf(frame), 0));
        }

        public void Dispose()
        {
        }
    }
}

/// <summary>Records the exports; names follow the real rules, and names listed in <see cref="Existing"/> are in use.</summary>
internal sealed class FakeFrameExporter : IFrameExporter
{
    public ConcurrentQueue<FrameExportRequest> Requests { get; } = new();

    public HashSet<string> Unwritable { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<bool> CanWriteAsync(string folder, CancellationToken cancellationToken) => Task.FromResult(!Unwritable.Contains(folder));

    public Task<FrameExportResult> ExportAsync(FrameExportRequest request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        if (Unwritable.Contains(request.Folder))
        {
            return Task.FromResult(new FrameExportResult(null, "This folder cannot be written to. Choose another folder."));
        }

        var name = request.Kind == FrameExportKind.OneFile
            ? FrameExport.SingleName(request.A.Path, request.A.FrameNumber)
            : FrameExport.CompositeName(request.A.Path, request.B!.Path, request.A.FrameNumber, request.B.FrameNumber, request.Kind);
        name = request.AlphaMask ? FrameExport.AlphaMaskName(name) : name;
        var free = FrameExport.FreeName(name, n => Existing.Contains(Path.Combine(request.Folder, n)));
        var file = Path.Combine(request.Folder, free);
        Existing.Add(file);
        return Task.FromResult(new FrameExportResult(file, null));
    }
}
