using System.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.Theme;

/// <summary>Seed and timing of the sidebar artwork.</summary>
/// <param name="Seed">Composition seed: random at every start (spec/25), fixed in tests.</param>
/// <param name="Debounce">Delay before re-rendering after a scaling or colour change (~250 ms; zero in tests).</param>
public sealed record SidebarThemeOptions(ulong Seed, TimeSpan Debounce)
{
    public static SidebarThemeOptions ForThisRun() => new((ulong)Random.Shared.NextInt64(), TimeSpan.FromMilliseconds(250));
}

/// <summary>
/// Keeps the tile of the sidebar artwork up to date (spec/25): renders only when the render scaling or the theme colour changes, one
/// background render at a time at low priority, a newer request cancels the older one, the UI thread only swaps a finished bitmap
/// and the previous bitmap is released. Any rendering failure is logged once and the sidebar stays plain for the rest of the session.
/// Purely decorative: nothing depends on it.
/// </summary>
public sealed partial class SidebarThemeService : ObservableObject, IDisposable
{
    private readonly ISidebarArtRasterizer _rasterizer;
    private readonly IThemeColorSource _colors;
    private readonly IAppLog _log;
    private readonly SidebarThemeOptions _options;
    private CancellationTokenSource? _cts;
    private Task _pipeline = Task.CompletedTask;
    private double? _scale;
    private (double Scale, Rgb Color)? _lastRequest;
    private int _inFlight;
    private int _maxInFlight;
    private int _released;
    private bool _disposed;

    public SidebarThemeService(ISidebarArtRasterizer rasterizer, IThemeColorSource colors, IAppLog log, SidebarThemeOptions options)
    {
        _rasterizer = rasterizer;
        _colors = colors;
        _log = log;
        _options = options;
        _colors.Changed += OnColorChanged;
    }

    /// <summary>The theme colour in use (Windows accent or custom): also used by the Settings > Storage highlight.</summary>
    public IThemeColorSource Colors => _colors;

    /// <summary>The current tile at device pixel size, or null (plain sidebar) before the first render and after a failure.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArt))]
    public partial Bitmap? Art { get; private set; }

    public bool HasArt => Art is not null;

    /// <summary>True after a rendering failure: no further renders this session.</summary>
    public bool Failed { get; private set; }

    /// <summary>Number of finished renders shown so far.</summary>
    public int RenderCount { get; private set; }

    /// <summary>Highest number of renders that ran at the same time (must stay 1).</summary>
    public int MaxRendersInFlight => Volatile.Read(ref _maxInFlight);

    /// <summary>Number of previous bitmaps released after a swap or a failure.</summary>
    public int ReleasedBitmaps => _released;

    /// <summary>Called by the view (UI thread) with the render scaling. The size of the sidebar does not matter: the tile repeats over it.</summary>
    public void UpdateScale(double scale)
    {
        if (!(scale > 0) || double.IsInfinity(scale))
        {
            return;
        }

        _scale = scale;
        Request();
    }

    /// <summary>Completes when no render is pending or running (tests, measurements).</summary>
    public Task WhenIdle() => _pipeline;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _colors.Changed -= OnColorChanged;
        _cts?.Cancel();
        var old = Art;
        Art = null;
        Release(old);
    }

    private void OnColorChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Request);

    private void Request()
    {
        if (_disposed || Failed || _scale is not { } scale)
        {
            return;
        }

        var request = (scale, _colors.Current);
        if (_lastRequest == request)
        {
            return;
        }

        var delay = _lastRequest is null ? TimeSpan.Zero : _options.Debounce;
        _lastRequest = request;
        // Cancel only: the older run may still be using its token. These sources have no timer or registrations, so they need no Dispose.
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var previous = _pipeline;
        _pipeline = Task.Run(() => RunAsync(previous, request, delay, token));
    }

    private async Task RunAsync(Task previous, (double Scale, Rgb Color) request, TimeSpan delay, CancellationToken token)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
            }

            // One render at a time: wait for the one before (it was cancelled and stops quickly)
            await previous.ConfigureAwait(false);
            if (token.IsCancellationRequested)
            {
                return;
            }

            var bitmap = Render(request, token);
            if (bitmap is not null)
            {
                Dispatcher.UIThread.Post(() => Swap(bitmap, token));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private Bitmap? Render((double Scale, Rgb Color) request, CancellationToken token)
    {
        var running = Interlocked.Increment(ref _inFlight);
        InterlockedMax(ref _maxInFlight, running);
        var thread = Thread.CurrentThread;
        var priority = thread.Priority;
        try
        {
            thread.Priority = ThreadPriority.BelowNormal;
            var watch = Stopwatch.StartNew();
            using var sk = _rasterizer.Render(_options.Seed, request.Scale, request.Color, token);
            var dpi = 96 * request.Scale;
            var bitmap = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, sk.GetPixels(), new PixelSize(sk.Width, sk.Height), new Vector(dpi, dpi), sk.RowBytes);
            _log.Info(FormattableString.Invariant($"Sidebar artwork rendered: tile of {sk.Width}x{sk.Height} px, colour {request.Color}, {watch.ElapsedMilliseconds} ms."));
            return bitmap;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return null;
        }
#pragma warning disable CA1031 // Decorative feature: any failure (Skia, out of memory, ...) falls back to the plain sidebar (spec/25)
        catch (Exception ex) when (!token.IsCancellationRequested)
#pragma warning restore CA1031
        {
            Dispatcher.UIThread.Post(() => Fail(ex));
            return null;
        }
#pragma warning disable CA1031 // Anything thrown after cancellation belongs to an abandoned render: not a failure
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
        finally
        {
            thread.Priority = priority;
            Interlocked.Decrement(ref _inFlight);
        }
    }

    private void Swap(Bitmap bitmap, CancellationToken token)
    {
        if (_disposed || Failed || token.IsCancellationRequested)
        {
            Release(bitmap);
            return;
        }

        var old = Art;
        Art = bitmap;
        RenderCount++;
        Release(old);
    }

    private void Fail(Exception ex)
    {
        if (Failed)
        {
            return;
        }

        Failed = true;
        _log.Warn("Sidebar artwork rendering failed; the sidebar stays plain for this session.", ex);
        var old = Art;
        Art = null;
        Release(old);
    }

    private void Release(Bitmap? bitmap)
    {
        if (bitmap is not null)
        {
            bitmap.Dispose();
            _released++;
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
