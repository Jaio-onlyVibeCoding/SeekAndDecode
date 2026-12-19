using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Infrastructure.Frames;
using SeekAndDecode.Infrastructure.Logging;
using PixelSize = SeekAndDecode.Core.Frames.PixelSize;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// One file in the Frame viewer (A, or B of a comparison): its index, the frame on screen and the request in flight (spec/50).
/// UI thread only. A new request cancels the one before (rapid stepping never queues up).
/// </summary>
public sealed partial class FrameSideViewModel : ObservableObject, IDisposable
{
    /// <summary>A request taking longer than this shows the loading state; a quicker one does not flash it.</summary>
    internal static TimeSpan LoadingDelay { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Frames decoded ahead of a step back, so that the next steps back come from the cache (at most this many, fewer for large frames).</summary>
    private const int BackFillFrames = 12;

    private readonly IFrameService _frames;
    private readonly IAppLog _log;
    private readonly string _label;
    private CancellationTokenSource? _open;
    private CancellationTokenSource? _request;
    private CancellationTokenSource? _preview;
    private CancellationTokenSource? _index;
    private int _requestNumber;

    public FrameSideViewModel(IFrameService frames, IAppLog log, string label)
    {
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _label = label;
    }

    /// <summary>A new frame (or preview) arrived, or the file changed: the window renders again.</summary>
    public event EventHandler? FrameChanged;

    /// <summary>The index grew or finished: counts and labels may change.</summary>
    public event EventHandler? IndexChanged;

    public IFrameSource? Source { get; private set; }

    public FrameIndex Index { get; private set; } = FrameIndex.Empty;

    /// <summary>The frame on screen (exact, or the preview while the timeline is dragged).</summary>
    public DecodedFrame? Frame { get; private set; }

    public bool IsPreview { get; private set; }

    /// <summary>0-based frame on screen; with <see cref="IsExact"/> false it is an estimate (decision M4b-4).</summary>
    public int Current { get; private set; }

    public bool IsExact { get; private set; }

    /// <summary>The size frames are decoded at: the displayed size, or A's size for B in Difference mode.</summary>
    public PixelSize RequestSize { get; set; }

    [ObservableProperty]
    public partial string Path { get; private set; } = "";

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string Error { get; private set; } = "";

    public bool HasError => Error.Length > 0;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsIndexing { get; private set; }

    [ObservableProperty]
    public partial string IndexText { get; private set; } = "";

    [ObservableProperty]
    public partial string FrameText { get; private set; } = "";

    [ObservableProperty]
    public partial string TimecodeText { get; private set; } = "";

    /// <summary>"end of file" / "before start" when a linked position is outside this file.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasState))]
    public partial string StateText { get; set; } = "";

    public bool HasState => StateText.Length > 0;

    /// <summary>What is drawn for this side (view mode applied).</summary>
    [ObservableProperty]
    public partial Bitmap? Image { get; private set; }

    public FrameSourceInfo? Info => Source?.Info;

    public PixelSize DisplaySize => Source?.Info.DisplaySize ?? new PixelSize(16, 9);

    /// <summary>A still image: one frame, no timeline in a comparison (decision M4b-7).</summary>
    public bool IsImage => Info?.IsImage == true;

    /// <summary>This file's own timeline in a comparison: seconds from its first frame (decision M4b-5).</summary>
    [ObservableProperty]
    public partial double TimelineValue { get; set; }

    [ObservableProperty]
    public partial double TimelineMaximum { get; set; } = 1;

    /// <summary>Frames known, or an estimate from duration and frame rate while the index is read.</summary>
    public int Count => Index.IsComplete ? Index.Count : Math.Max(Index.Count, EstimatedTotal ?? 0);

    public int? EstimatedTotal => Info is { DurationSeconds: { } d, FrameRate: { } r } && !Index.IsComplete ? Math.Max(1, (int)Math.Round(d * r)) : null;

    public bool CanGoLast => Index.IsComplete && Index.Count > 0;

    /// <summary>Seconds from the first frame to the end: the timeline.</summary>
    public double Duration => Math.Max(Info?.DurationSeconds ?? 0, Index.Count > 0 ? Index.TimecodeOf(Index.Count - 1) : 0);

    /// <summary>The file time of the first frame: timecodes count from it.</summary>
    public double FirstTime => Index.Count > 0 ? Index.TimeOf(0) : Info?.StartTime ?? 0;

    /// <summary>For tests: the open, index and frame work has finished.</summary>
    internal Task WhenIdle => Task.WhenAll(_openTask, _indexTask, _frameTask, _previewTask);

    private Task _openTask = Task.CompletedTask;
    private Task _indexTask = Task.CompletedTask;
    private Task _frameTask = Task.CompletedTask;
    private Task _previewTask = Task.CompletedTask;

    /// <summary>
    /// Opens a file and shows a frame: the first, the one with this 1-based number when the place is kept (decision M4b-3), or the one on
    /// screen this many seconds after the first frame (B linked by time, decision M4b-10).
    /// </summary>
    public Task OpenAsync(string path, int? keepFrameNumber, double? startSeconds = null)
    {
        _openTask = OpenCoreAsync(path, keepFrameNumber, startSeconds);
        return _openTask;
    }

    private async Task OpenCoreAsync(string path, int? keepFrameNumber, double? startSeconds)
    {
        Close();
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        IsOpen = true;
        IsLoading = true;
        FrameText = "Opening...";
        var cancel = _open = new CancellationTokenSource();
        try
        {
            var opened = await _frames.OpenAsync(path, cancel.Token);
            if (cancel.IsCancellationRequested)
            {
                opened.Source?.Dispose();
                return;
            }

            if (opened.Source is null)
            {
                IsLoading = false;
                FrameText = "";
                Error = opened.Error ?? "This file cannot be shown.";
                FrameChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            Source = opened.Source;
            OnPropertyChanged(nameof(DisplaySize));
            OnPropertyChanged(nameof(IsImage));
            RequestSize = Source.Info.DisplaySize;
            StartIndex();
            Current = Math.Max(0, (keepFrameNumber ?? 1) - 1);
            if (startSeconds is { } seconds && seconds > 0)
            {
                ShowTime(Source.Info.StartTime + seconds, exact: true, backFill: false);
            }
            else if (Current == 0)
            {
                ShowTime(Source.Info.StartTime, exact: true, backFill: false);
            }
            else
            {
                ShowFrame(Current, backFill: false);
            }
        }
        catch (OperationCanceledException)
        {
            // Another file was opened meanwhile.
        }
        catch (Exception ex)
        {
            _log.Error($"Frame viewer: opening {path} failed.", ex);
            Error = "This file cannot be shown: " + ex.Message;
            IsLoading = false;
        }
    }

    private void StartIndex()
    {
        var source = Source!;
        var cancel = _index = new CancellationTokenSource();
        IsIndexing = true;
        IndexText = FrameViewerTexts.IndexProgress(0, EstimatedTotal);
        var progress = new Progress<FrameIndex>(index =>
        {
            if (!cancel.IsCancellationRequested && !index.IsComplete && index.Count > Index.Count)
            {
                ApplyIndex(index);
            }
        });
        _indexTask = ReadIndexAsync(source, progress, cancel.Token);
    }

    private async Task ReadIndexAsync(IFrameSource source, IProgress<FrameIndex> progress, CancellationToken cancellationToken)
    {
        try
        {
            var index = await Task.Run(() => source.ReadIndexAsync(progress, cancellationToken), cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
            {
                ApplyIndex(index);
            }
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }
        catch (Exception ex)
        {
            _log.Error($"Frame viewer: reading the frame index of {source.Path} failed.", ex);
            IsIndexing = false;
            IndexText = "The frames could not be counted.";
        }
    }

    private void ApplyIndex(FrameIndex index)
    {
        Index = index;
        IsIndexing = !index.IsComplete;
        IndexText = index.IsComplete ? "" : FrameViewerTexts.IndexProgress(index.Count, EstimatedTotal);
        if (index.IsComplete && index.Count == 0)
        {
            IndexText = "The frames could not be counted: Last and frame numbers are estimates.";
        }

        // A frame shown by time gets its real number as soon as the index knows it.
        if (Frame is { } frame && !IsExact && index.Find(frame.Time) is { } found)
        {
            Current = found;
            IsExact = true;
        }

        UpdateLabels();
        IndexChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows a 0-based frame. Past the indexed part of an index still being read it goes by time and the number becomes an estimate.</summary>
    public void ShowFrame(int frame, bool backFill)
    {
        if (Source is null)
        {
            return;
        }

        frame = Math.Max(0, frame);
        if (frame < Index.Count)
        {
            Current = frame;
            var from = backFill ? Index.TimeOf(Math.Max(0, frame - BackFillCount())) : (double?)null;
            Request(Index.TimeOf(frame), from, frame);
        }
        else if (Index.IsComplete && Index.Count > 0)
        {
            ShowFrame(Index.Count - 1, backFill);
        }
        else
        {
            Current = frame;
            Request(FirstTime + (frame / (Info?.FrameRate ?? 25)), null, null);
        }
    }

    /// <summary>Shows the frame on screen at a file time (Go to a timecode, the timeline, the next frame when numbers are estimates).</summary>
    public void ShowTime(double time, bool exact, bool backFill)
    {
        if (Source is null)
        {
            return;
        }

        if (Index.FrameShownAt(time) is { } frame && (Index.IsComplete || frame < Index.Count - 1))
        {
            ShowFrame(frame, backFill);
            return;
        }

        Request(time, null, exact ? Index.Find(time) : null);
    }

    /// <summary>Steps when the numbers are estimates: the frame right after, or about one frame before, the one on screen.</summary>
    public void StepByTime(int direction)
    {
        if (Frame is not { } frame)
        {
            return;
        }

        var step = 1 / (Info?.FrameRate ?? 25);
        Request(direction > 0 ? frame.Time + (2 * FrameIndex.MatchTolerance) : Math.Max(FirstTime, frame.Time - step), direction < 0 ? frame.Time - (BackFillCount() * step) : null, null);
    }

    /// <summary>The fast approximate frame while the timeline is dragged (spec/50).</summary>
    public void ShowPreview(double time)
    {
        if (Source is not { } source)
        {
            return;
        }

        // An exact frame still on its way is out of date while the timeline moves: it must not replace the preview.
        _request?.Cancel();
        _requestNumber++;
        IsLoading = false;
        _preview?.Cancel();
        var cancel = _preview = new CancellationTokenSource();
        var size = FrameGeometry.FitInside(RequestSize, 640, 640);
        _previewTask = PreviewAsync(source, time, size, cancel.Token);
    }

    private async Task PreviewAsync(IFrameSource source, double time, PixelSize size, CancellationToken cancellationToken)
    {
        try
        {
            var frame = await Task.Run(() => source.GetPreviewAsync(time, size, cancellationToken), cancellationToken);
            if (frame is not null && !cancellationToken.IsCancellationRequested)
            {
                Frame = frame;
                IsPreview = true;
                Current = Index.Find(frame.Time) ?? Estimate(frame.Time);
                IsExact = Index.Find(frame.Time) is not null;
                UpdateLabels();
                FrameChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            // A newer position.
        }
        catch (Exception ex)
        {
            _log.Warn($"Frame viewer: preview of {source.Path} failed: {ex.Message}");
        }
    }

    /// <summary>Stops the preview: the exact frame follows.</summary>
    public void EndPreview()
    {
        _preview?.Cancel();
    }

    private int BackFillCount()
    {
        var bytes = Math.Max(1, RequestSize.Bytes);
        return (int)Math.Clamp(FfmpegFrameSource.DefaultCacheBytes / 2 / bytes, 1, BackFillFrames);
    }

    private void Request(double time, double? cacheFrom, int? knownFrame)
    {
        var source = Source!;
        _request?.Cancel();
        _preview?.Cancel();
        var cancel = _request = new CancellationTokenSource();
        var number = ++_requestNumber;
        if (knownFrame is { } k)
        {
            Current = k;
            IsExact = true;
            UpdateLabels(time);
        }

        _frameTask = LoadAsync(source, time, cacheFrom, RequestSize, number, cancel.Token);
    }

    private async Task LoadAsync(IFrameSource source, double time, double? cacheFrom, PixelSize size, int number, CancellationToken cancellationToken)
    {
        // The indicator waits on its own token: it must not light up after the frame has arrived.
        using var done = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var loading = ShowLoadingLaterAsync(number, done.Token);
        try
        {
            var frame = await Task.Run(() => source.GetFrameAsync(time, cacheFrom, size, cancellationToken), cancellationToken);
            if (cancellationToken.IsCancellationRequested || number != _requestNumber)
            {
                return;
            }

            IsLoading = false;
            if (frame is null)
            {
                Error = "This frame could not be decoded. See the log for details.";
                FrameChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            Error = "";
            Frame = frame;
            IsPreview = false;
            if (Index.Find(frame.Time) is { } found)
            {
                Current = found;
                IsExact = true;
            }
            else
            {
                Current = Estimate(frame.Time);
                IsExact = false;
            }

            UpdateLabels();
            FrameChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // A newer request replaced this one.
        }
        catch (ObjectDisposedException)
        {
            // The file was closed meanwhile.
        }
        catch (Exception ex)
        {
            _log.Error($"Frame viewer: decoding {source.Path} at {time:0.000} s failed.", ex);
            IsLoading = false;
            Error = "This frame could not be decoded: " + ex.Message;
        }
        finally
        {
            await done.CancelAsync();
            await loading;
        }
    }

    private async Task ShowLoadingLaterAsync(int number, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(LoadingDelay, cancellationToken);
            if (number == _requestNumber && !cancellationToken.IsCancellationRequested)
            {
                IsLoading = true;
            }
        }
        catch (OperationCanceledException)
        {
            // Done or replaced in time.
        }
    }

    /// <summary>The 1-based number of a frame from its own time: <see cref="Current"/> may already point at a frame still on its way.</summary>
    public int NumberOf(DecodedFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return (Index.Find(frame.Time) ?? Estimate(frame.Time)) + 1;
    }

    private int Estimate(double time) => Math.Max(0, (int)Math.Round((time - FirstTime) * (Info?.FrameRate ?? 25)));

    private void UpdateLabels(double? time = null)
    {
        var shownTime = time ?? Frame?.Time ?? FirstTime;
        FrameText = FrameViewerTexts.FrameLabel(
            IsExact ? Current + 1 : null,
            IsExact ? null : Current + 1,
            Index.IsComplete && Index.Count > 0 ? Index.Count : null,
            Index.IsComplete ? null : EstimatedTotal);
        TimecodeText = (IsExact ? "" : "~") + Timecode.Format(shownTime - FirstTime);
    }

    /// <summary>Puts the rendered view on screen; the previous image is released.</summary>
    public void SetImage(Bitmap? image)
    {
        var old = Image;
        Image = image;
        if (!ReferenceEquals(old, image))
        {
            old?.Dispose();
        }
    }

    /// <summary>Renders a BGRA frame in a view mode into a new bitmap. Safe off the UI thread.</summary>
    public static WriteableBitmap Render(DecodedFrame frame, FrameViewMode mode)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var size = frame.Size;
        var bitmap = new WriteableBitmap(new Avalonia.PixelSize(size.Width, size.Height), new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Unpremul);
        using var locked = bitmap.Lock();
        var target = new byte[size.Bytes];
        FramePixels.Render(frame.Pixels, target, size.Width, size.Height, mode);
        Copy(target, locked, size);
        return bitmap;
    }

    /// <summary>The Difference view of two frames of the same size, after the view mode.</summary>
    public static WriteableBitmap RenderDifference(DecodedFrame a, DecodedFrame b, FrameViewMode mode)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var size = a.Size;
        var viewA = new byte[size.Bytes];
        var viewB = new byte[size.Bytes];
        FramePixels.Render(a.Pixels, viewA, size.Width, size.Height, mode);
        FramePixels.Render(b.Pixels, viewB, size.Width, size.Height, mode);
        FramePixels.Difference(viewA, viewB, viewA, size.Width, size.Height);
        var bitmap = new WriteableBitmap(new Avalonia.PixelSize(size.Width, size.Height), new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Unpremul);
        using var locked = bitmap.Lock();
        Copy(viewA, locked, size);
        return bitmap;
    }

    private static void Copy(byte[] source, ILockedFramebuffer target, PixelSize size)
    {
        var rowBytes = size.Width * 4;
        for (var y = 0; y < size.Height; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(source, y * rowBytes, target.Address + (y * target.RowBytes), rowBytes);
        }
    }

    /// <summary>Closes the file: requests stop, its processes end.</summary>
    public void Close()
    {
        _open?.Cancel();
        _request?.Cancel();
        _preview?.Cancel();
        _index?.Cancel();
        _requestNumber++;
        Source?.Dispose();
        Source = null;
        OnPropertyChanged(nameof(DisplaySize));
        OnPropertyChanged(nameof(IsImage));
        Index = FrameIndex.Empty;
        Frame = null;
        IsOpen = false;
        IsExact = false;
        Current = 0;
        Error = "";
        IsLoading = false;
        IsIndexing = false;
        IndexText = "";
        FrameText = "";
        TimecodeText = "";
        StateText = "";
        SetImage(null);
    }

    public void Dispose()
    {
        Close();
        _open?.Dispose();
        _request?.Dispose();
        _preview?.Dispose();
        _index?.Dispose();
    }

    public override string ToString() => $"{_label}: {Name}";
}
