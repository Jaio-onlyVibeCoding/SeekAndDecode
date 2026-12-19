using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Infrastructure.IO;
using SkiaSharp;

namespace SeekAndDecode.App.Services;

/// <summary>The Windows dialogs of the Pixelmap Builder (decision M5b-4): colour, save, open image, folder.</summary>
public interface IPixelmapDialogs
{
    /// <summary>The Windows colour dialog at <paramref name="initialHex"/>. Color is null on Cancel; the 16 custom colours (#RRGGBB) come back either way.</summary>
    Task<(string? Color, IReadOnlyList<string> CustomColors)> PickColorAsync(string initialHex, IReadOnlyList<string> customColors);

    /// <summary>The Windows save dialog for a PNG; Windows asks before replacing a file when <paramref name="askToReplace"/> is true. Null when cancelled.</summary>
    Task<string?> SavePngAsync(string title, string suggestedName, string? folder, bool askToReplace);

    /// <summary>The Windows open dialog for one image file. Null when cancelled.</summary>
    Task<string?> OpenImageAsync(string title, string? folder);

    /// <summary>The Windows folder dialog. Null when cancelled.</summary>
    Task<string?> PickFolderAsync(string title, string? folder);
}

/// <summary>Decodes a logo file into straight RGBA (off the UI thread). Null when the file is missing or is not an image it can read.</summary>
public interface ILogoLoader
{
    Task<PatternImage?> LoadAsync(string path, CancellationToken cancellationToken);
}

/// <summary>What the Display Builder needs from the outside world.</summary>
public sealed record PixelmapServices(IPixelmapDialogs Dialogs, ILogoLoader Logos, IGlyphSource Glyphs);

/// <summary>The image files the logo dialog offers and the decoder reads.</summary>
public static class LogoFiles
{
    public static IReadOnlyList<string> Patterns { get; } = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp"];
}

/// <summary>The real dialogs, owned by the main window.</summary>
public sealed class WindowsPixelmapDialogs : IPixelmapDialogs
{
    public async Task<(string? Color, IReadOnlyList<string> CustomColors)> PickColorAsync(string initialHex, IReadOnlyList<string> customColors)
    {
        ArgumentNullException.ThrowIfNull(customColors);
        var initial = PatternColor.ParseOr(initialHex, PatternColor.White);
        var custom = Enumerable.Range(0, 16)
            .Select(i => i < customColors.Count ? PatternColor.ParseOr(customColors[i], PatternColor.White) : PatternColor.White)
            .Select(ToRgb)
            .ToList();
        var result = await WindowsColorDialog.PickAsync(OwnerHandle(), ToRgb(initial), custom);
        MainWindow()?.Activate();
        return (result.Color is { } c ? FromRgb(c).ToHex() : null, [.. result.CustomColors.Select(c => FromRgb(c).ToHex())]);
    }

    public async Task<string?> SavePngAsync(string title, string suggestedName, string? folder, bool askToReplace)
    {
        if (MainWindow()?.StorageProvider is not { } provider)
        {
            return null;
        }

        var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = "png",
            ShowOverwritePrompt = askToReplace,
            FileTypeChoices = [new FilePickerFileType("PNG image") { Patterns = ["*.png"] }],
            SuggestedStartLocation = await StartFolder(provider, folder),
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> OpenImageAsync(string title, string? folder)
    {
        if (MainWindow()?.StorageProvider is not { } provider)
        {
            return null;
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = [.. LogoFiles.Patterns] }],
            SuggestedStartLocation = await StartFolder(provider, folder),
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault();
    }

    public async Task<string?> PickFolderAsync(string title, string? folder)
    {
        var picked = await WindowsFolderDialog.PickFolderAsync(OwnerHandle(), title, folder);
        MainWindow()?.Activate();
        return picked;
    }

    private static async Task<IStorageFolder?> StartFolder(IStorageProvider provider, string? folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        try
        {
            return await provider.TryGetFolderFromPathAsync(folder);
        }
#pragma warning disable CA1031 // A folder that cannot be opened only loses the start place
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static int ToRgb(PatternColor c) => (c.R << 16) | (c.G << 8) | c.B;

    private static PatternColor FromRgb(int v) => new((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    private static Window? MainWindow() =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: Window window } ? window : null;

    private static IntPtr OwnerHandle() => MainWindow()?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
}

/// <summary>Decodes logos with SkiaSharp (shipped with Avalonia) into straight RGBA; at most 16384 px per side and 64 million pixels (256 MB).</summary>
public sealed class SkiaLogoLoader : ILogoLoader
{
    private const int MaxSide = PatternScene.MaxSide;

    /// <summary>Largest logo in pixels: 8192 x 8192, 256 MB once decoded.</summary>
    public const long MaxPixels = 8192L * 8192;

    public static bool FitsLimits(int width, int height) =>
        width > 0 && height > 0 && width <= MaxSide && height <= MaxSide && (long)width * height <= MaxPixels;

    public Task<PatternImage?> LoadAsync(string path, CancellationToken cancellationToken) => Task.Run(() => Load(path), cancellationToken);

    public static PatternImage? Load(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            // The size comes from the file header first: a huge image is refused before it is decoded (it would take gigabytes).
            using (var codec = SKCodec.Create(path))
            {
                if (codec is null || !FitsLimits(codec.Info.Width, codec.Info.Height))
                {
                    return null;
                }
            }

            using var decoded = SKBitmap.Decode(path);
            if (decoded is null || !FitsLimits(decoded.Width, decoded.Height) || decoded.Width <= 0 || decoded.Height <= 0 || decoded.Width > MaxSide || decoded.Height > MaxSide)
            {
                return null;
            }

            var info = new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var bytes = new byte[decoded.Width * decoded.Height * 4];
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                using var pixmap = decoded.PeekPixels();
                return pixmap is not null && pixmap.ReadPixels(info, handle.AddrOfPinnedObject(), info.RowBytes, 0, 0)
                    ? new PatternImage(decoded.Width, decoded.Height, bytes)
                    : null;
            }
            finally
            {
                handle.Free();
            }
        }
#pragma warning disable CA1031 // An unreadable file is "no logo", never a crash
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }
}

/// <summary>
/// Glyphs in Arial (bold for display names), rasterised by SkiaSharp with anti-aliasing (decision M5b-4). Thread-safe; glyphs up to 256 px are cached.
/// </summary>
public sealed class SkiaGlyphSource : IGlyphSource
{
    private const int MaxCachedSize = 256;

    private readonly ConcurrentDictionary<(char C, int Size, bool Bold), GlyphMask> _cache = new();
    private readonly Lock _lock = new();
    private readonly SKTypeface _regular;
    private readonly SKTypeface _bold;

    private SkiaGlyphSource()
    {
        _regular = SKTypeface.FromFamilyName("Arial", SKFontStyle.Normal) ?? SKTypeface.Default;
        _bold = SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold) ?? _regular;
    }

    public static SkiaGlyphSource Instance { get; } = new();

    public GlyphMask Glyph(char c, int size, bool bold)
    {
        size = Math.Max(1, size);
        return size <= MaxCachedSize ? _cache.GetOrAdd((c, size, bold), k => Render(k.C, k.Size, k.Bold)) : Render(c, size, bold);
    }

    public GlyphMetrics Metrics(int size, bool bold)
    {
        lock (_lock)
        {
            using var font = Font(Math.Max(1, size), bold);
            var m = font.Metrics;
            return new GlyphMetrics(-m.Ascent, m.Descent);
        }
    }

    private SKFont Font(int size, bool bold) => new(bold ? _bold : _regular, size) { Edging = SKFontEdging.Antialias, Subpixel = false };

    private GlyphMask Render(char c, int size, bool bold)
    {
        lock (_lock)
        {
            using var font = Font(size, bold);
            var text = c.ToString();
            var advance = font.MeasureText(text, out var bounds);
            if (char.IsWhiteSpace(c) || char.IsSurrogate(c) || bounds.IsEmpty)
            {
                return GlyphMask.Empty(advance);
            }

            var left = (int)Math.Floor(bounds.Left) - 1;
            var top = (int)Math.Floor(bounds.Top) - 1;
            var width = (int)Math.Ceiling(bounds.Right) + 1 - left;
            var height = (int)Math.Ceiling(bounds.Bottom) + 1 - top;
            using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = SKColors.White, IsAntialias = true })
            {
                canvas.Clear(SKColors.Transparent);
                canvas.DrawText(text, -left, -top, font, paint);
            }

            var alpha = new byte[width * height];
            var span = bitmap.GetPixelSpan();
            for (var y = 0; y < height; y++)
            {
                span.Slice(y * bitmap.RowBytes, width).CopyTo(alpha.AsSpan(y * width, width));
            }

            return new GlyphMask(width, height, left, top, advance, alpha);
        }
    }
}
