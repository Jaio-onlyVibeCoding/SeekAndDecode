namespace SeekAndDecode.Core.Frames;

/// <summary>The view modes of the Frame viewer (spec/50).</summary>
public enum FrameViewMode
{
    /// <summary>The colour of the frame, opaque.</summary>
    Normal,

    /// <summary>The frame over a grey checkerboard where it is transparent.</summary>
    AlphaOverCheckerboard,

    /// <summary>The alpha channel as grey: white opaque, black transparent.</summary>
    AlphaMask,
}

/// <summary>
/// Turns decoded frames (BGRA, straight alpha, 4 bytes per pixel, rows without padding) into what is shown. Pure: the caller owns the buffers.
/// The view modes are never baked into a single-file export (spec/50): this is for the screen only.
/// </summary>
public static class FramePixels
{
    /// <summary>Squares of the checkerboard, in frame pixels.</summary>
    public const int CheckerSize = 8;

    private const byte CheckerLight = 0x99;
    private const byte CheckerDark = 0x66;

    public static void Render(ReadOnlySpan<byte> source, Span<byte> target, int width, int height, FrameViewMode mode)
    {
        Check(source, target, width, height);
        switch (mode)
        {
            case FrameViewMode.AlphaOverCheckerboard:
                OverCheckerboard(source, target, width, height);
                break;
            case FrameViewMode.AlphaMask:
                AlphaMask(source, target);
                break;
            default:
                Opaque(source, target);
                break;
        }
    }

    /// <summary>Spec/50 Difference: identical pixels are black, differences bright. Both inputs the same size; the result is opaque.</summary>
    public static void Difference(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, Span<byte> target, int width, int height)
    {
        Check(a, target, width, height);
        Check(b, target, width, height);
        for (var i = 0; i < target.Length; i += 4)
        {
            target[i] = (byte)Math.Abs(a[i] - b[i]);
            target[i + 1] = (byte)Math.Abs(a[i + 1] - b[i + 1]);
            target[i + 2] = (byte)Math.Abs(a[i + 2] - b[i + 2]);
            target[i + 3] = 255;
        }
    }

    /// <summary>True when every colour byte is 0: what the difference of a file with itself must give.</summary>
    public static bool IsBlack(ReadOnlySpan<byte> bgra)
    {
        for (var i = 0; i < bgra.Length; i += 4)
        {
            if (bgra[i] != 0 || bgra[i + 1] != 0 || bgra[i + 2] != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The checkerboard colour behind a pixel.</summary>
    public static byte CheckerAt(int x, int y) => ((x / CheckerSize) + (y / CheckerSize)) % 2 == 0 ? CheckerLight : CheckerDark;

    private static void Opaque(ReadOnlySpan<byte> source, Span<byte> target)
    {
        source.CopyTo(target);
        for (var i = 3; i < target.Length; i += 4)
        {
            target[i] = 255;
        }
    }

    private static void AlphaMask(ReadOnlySpan<byte> source, Span<byte> target)
    {
        for (var i = 0; i < target.Length; i += 4)
        {
            var alpha = source[i + 3];
            target[i] = alpha;
            target[i + 1] = alpha;
            target[i + 2] = alpha;
            target[i + 3] = 255;
        }
    }

    private static void OverCheckerboard(ReadOnlySpan<byte> source, Span<byte> target, int width, int height)
    {
        for (var y = 0; y < height; y++)
        {
            var row = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var i = row + (x * 4);
                var alpha = source[i + 3];
                var back = CheckerAt(x, y);
                target[i] = Blend(source[i], back, alpha);
                target[i + 1] = Blend(source[i + 1], back, alpha);
                target[i + 2] = Blend(source[i + 2], back, alpha);
                target[i + 3] = 255;
            }
        }
    }

    private static byte Blend(byte colour, byte back, byte alpha) => (byte)(((colour * alpha) + (back * (255 - alpha)) + 127) / 255);

    private static void Check(ReadOnlySpan<byte> source, Span<byte> target, int width, int height)
    {
        var bytes = (long)width * height * 4;
        if (width <= 0 || height <= 0 || source.Length < bytes || target.Length < bytes)
        {
            throw new ArgumentException("The buffers do not hold a frame of this size.");
        }
    }
}

/// <summary>
/// Zoom of the Frame viewer (decision M4b-1): Fit by default, 1:1, wheel zoom around the pointer and drag to pan. One state is shared by A and B
/// so that they stay linked: the scale is in screen pixels per frame pixel and the centre is a fraction of the frame, so frames of different sizes follow each other.
/// </summary>
public sealed record FrameZoom
{
    public const double MinimumScale = 0.05;
    public const double MaximumScale = 32;

    public static FrameZoom Fit { get; } = new();

    /// <summary>Fit the frame in the view; otherwise <see cref="Scale"/> applies.</summary>
    public bool IsFit { get; init; } = true;

    public double Scale { get; init; } = 1;

    /// <summary>The point of the frame at the centre of the view, 0..1 on each side.</summary>
    public double CenterX { get; init; } = 0.5;

    public double CenterY { get; init; } = 0.5;

    public static FrameZoom OneToOne { get; } = new() { IsFit = false, Scale = 1 };

    public static double FitScale(PixelSize frame, double viewWidth, double viewHeight) =>
        frame.Width <= 0 || frame.Height <= 0 || viewWidth <= 0 || viewHeight <= 0 ? 1 : Math.Min(viewWidth / frame.Width, viewHeight / frame.Height);

    public double EffectiveScale(PixelSize frame, double viewWidth, double viewHeight) => IsFit ? FitScale(frame, viewWidth, viewHeight) : Scale;

    /// <summary>Where the frame is drawn in the view: left, top, width, height.</summary>
    public (double X, double Y, double Width, double Height) Placement(PixelSize frame, double viewWidth, double viewHeight)
    {
        var scale = EffectiveScale(frame, viewWidth, viewHeight);
        var width = frame.Width * scale;
        var height = frame.Height * scale;
        if (IsFit)
        {
            return ((viewWidth - width) / 2, (viewHeight - height) / 2, width, height);
        }

        return ((viewWidth / 2) - (CenterX * width), (viewHeight / 2) - (CenterY * height), width, height);
    }

    /// <summary>Zooms by a factor keeping the frame point under the pointer where it is.</summary>
    public FrameZoom ZoomAt(double factor, double pointerX, double pointerY, PixelSize frame, double viewWidth, double viewHeight)
    {
        var (x, y, width, height) = Placement(frame, viewWidth, viewHeight);
        if (width <= 0 || height <= 0)
        {
            return this;
        }

        var scale = Math.Clamp(EffectiveScale(frame, viewWidth, viewHeight) * factor, MinimumScale, MaximumScale);
        var u = (pointerX - x) / width;
        var v = (pointerY - y) / height;
        var newWidth = frame.Width * scale;
        var newHeight = frame.Height * scale;

        // The frame point (u, v) stays under the pointer: pointer = view/2 - center*size + u*size.
        return new FrameZoom
        {
            IsFit = false,
            Scale = scale,
            CenterX = Math.Clamp(u + (((viewWidth / 2) - pointerX) / newWidth), 0, 1),
            CenterY = Math.Clamp(v + (((viewHeight / 2) - pointerY) / newHeight), 0, 1),
        };
    }

    /// <summary>Drags the frame by screen pixels.</summary>
    public FrameZoom PanBy(double dx, double dy, PixelSize frame, double viewWidth, double viewHeight)
    {
        var scale = EffectiveScale(frame, viewWidth, viewHeight);
        var width = frame.Width * scale;
        var height = frame.Height * scale;
        if (width <= 0 || height <= 0)
        {
            return this;
        }

        return new FrameZoom
        {
            IsFit = false,
            Scale = scale,
            CenterX = Math.Clamp((IsFit ? 0.5 : CenterX) - (dx / width), 0, 1),
            CenterY = Math.Clamp((IsFit ? 0.5 : CenterY) - (dy / height), 0, 1),
        };
    }

    /// <summary>"Fit", "100%", "250%".</summary>
    public string Describe(PixelSize frame, double viewWidth, double viewHeight) =>
        IsFit ? "Fit" : Math.Round(EffectiveScale(frame, viewWidth, viewHeight) * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
}
