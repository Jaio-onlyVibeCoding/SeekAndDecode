using System.Runtime.InteropServices;

namespace SeekAndDecode.Core.Pixelmap;

/// <summary>
/// Which part of the canvas is rendered and at what size: output pixel (u, v) covers canvas pixels from (u + OffsetX) / Scale to (u + 1 + OffsetX) / Scale.
/// Export uses <see cref="Native"/> (scale 1, no offset); the on-screen preview uses a smaller or larger scale and an offset (zoom and pan).
/// </summary>
public sealed record PatternView(double Scale, int OffsetX, int OffsetY, int Width, int Height)
{
    public static PatternView Native(PatternScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return new PatternView(1, 0, 0, scene.Width, scene.Height);
    }
}

/// <summary>
/// Renders a scene a band of rows at a time (spec/55: a 16384 x 16384 map never needs the whole image in memory).
/// Pixels are RGBA words, R in the lowest byte (byte order R, G, B, A); alpha is 255 except on a transparent background.
/// At scale 1 rectangles, lines and rings land on whole pixels exactly; at other scales edges are rounded and a shape never gets thinner than one output pixel,
/// so thin borders stay visible in a zoomed-out preview. Text and images are blended by their alpha, sampled bilinearly.
/// </summary>
public sealed class PatternRasterizer
{
    private readonly PatternScene _scene;
    private readonly PatternView _view;
    private readonly Entry[] _entries;
    private readonly uint _background;

    public PatternRasterizer(PatternScene scene, PatternView view)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        _view = view ?? throw new ArgumentNullException(nameof(view));
        if (!(view.Scale > 0) || double.IsInfinity(view.Scale))
        {
            throw new ArgumentOutOfRangeException(nameof(view), "The scale must be a positive number.");
        }

        _background = scene.Transparent ? 0u : scene.Background.Rgba;
        var list = new List<Entry>(scene.Shapes.Count);
        foreach (var shape in scene.Shapes)
        {
            var top = (int)Math.Floor((shape.Top * view.Scale) - view.OffsetY) - 1;
            var bottom = (int)Math.Ceiling((shape.Bottom * view.Scale) - view.OffsetY) + 1;
            if (bottom < 0 || top >= view.Height)
            {
                continue;
            }

            list.Add(new Entry(shape, top, bottom));
        }

        _entries = [.. list];
    }

    public PatternView View => _view;

    public PatternScene Scene => _scene;

    /// <summary>Renders output rows <paramref name="y0"/> .. <paramref name="y0"/> + <paramref name="rows"/> - 1 into <paramref name="pixels"/> (row after row, View.Width words each).</summary>
    public void RenderRows(int y0, int rows, Span<uint> pixels)
    {
        var width = _view.Width;
        if (y0 < 0 || rows < 0 || y0 + rows > _view.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(rows), "The rows are outside the view.");
        }

        if (pixels.Length < width * rows)
        {
            throw new ArgumentException("The buffer is too small for the rows.", nameof(pixels));
        }

        pixels[..(width * rows)].Fill(_background);
        foreach (var entry in _entries)
        {
            if (entry.Bottom <= y0 || entry.Top >= y0 + rows)
            {
                continue;
            }

            var from = Math.Max(y0, entry.Top);
            var to = Math.Min(y0 + rows, entry.Bottom);
            switch (entry.Shape)
            {
                case RectShape r:
                    DrawRect(r.Rect, r.Color.Rgba, y0, from, to, pixels);
                    break;
                case LineShape l:
                    DrawLine(l, y0, from, to, pixels);
                    break;
                case RingShape g:
                    DrawRing(g, y0, from, to, pixels);
                    break;
                case GlyphRunShape t:
                    DrawGlyphRun(t, y0, from, to, pixels);
                    break;
                case ImageShape i:
                    DrawImage(i, y0, from, to, pixels);
                    break;
                case RampShape p:
                    DrawRamp(p, y0, from, to, pixels);
                    break;
            }
        }
    }

    /// <summary>Renders the whole view into one RGBA byte array (for previews and tests; export uses <see cref="RenderRows"/>).</summary>
    public byte[] RenderAll()
    {
        var bytes = new byte[checked(_view.Width * _view.Height * 4)];
        RenderRows(0, _view.Height, MemoryMarshal.Cast<byte, uint>(bytes.AsSpan()));
        return bytes;
    }

    private static int Round(double v) => (int)Math.Floor(v + 0.5);

    /// <summary>The output span of canvas edges a..b on one axis; never empty when the canvas span is not.</summary>
    private (int Start, int End) MapSpan(int a, int b, int offset)
    {
        var s = Round(a * _view.Scale) - offset;
        var e = Round(b * _view.Scale) - offset;
        if (e <= s && b > a)
        {
            e = s + 1;
        }

        return (s, e);
    }

    private void FillSpan(Span<uint> pixels, int rowIndex, int x0, int x1, uint color)
    {
        var width = _view.Width;
        x0 = Math.Max(x0, 0);
        x1 = Math.Min(x1, width);
        if (x1 > x0)
        {
            pixels.Slice((rowIndex * width) + x0, x1 - x0).Fill(color);
        }
    }

    private void DrawRect(PixelRect rect, uint color, int y0, int from, int to, Span<uint> pixels)
    {
        var (ys, ye) = MapSpan(rect.Y, rect.Bottom, _view.OffsetY);
        var (xs, xe) = MapSpan(rect.X, rect.Right, _view.OffsetX);
        for (var y = Math.Max(from, ys); y < Math.Min(to, ye); y++)
        {
            FillSpan(pixels, y - y0, xs, xe, color);
        }
    }

    private void DrawLine(LineShape line, int y0, int from, int to, Span<uint> pixels)
    {
        var s = _view.Scale;
        var px0 = (line.X0 * s) - _view.OffsetX;
        var py0 = (line.Y0 * s) - _view.OffsetY;
        var dx = (line.X1 - line.X0) * s;
        var dy = (line.Y1 - line.Y0) * s;
        var lengthSquared = (dx * dx) + (dy * dy);
        if (lengthSquared <= 0)
        {
            return;
        }

        var length = Math.Sqrt(lengthSquared);
        var half = Math.Max(line.Width * s, 1) / 2 * length;
        var color = line.Color.Rgba;
        for (var y = from; y < to; y++)
        {
            var ry = y + 0.5 - py0;

            // Distance from the line: |dy * xc - dy * px0 - ry * dx| <= half.
            if (!Solve(dy, (-dy * px0) - (ry * dx), -half, half, out var a1, out var b1))
            {
                continue;
            }

            // Between the two ends: 0 <= dx * xc - dx * px0 + ry * dy <= length^2.
            if (!Solve(dx, (-dx * px0) + (ry * dy), 0, lengthSquared, out var a2, out var b2))
            {
                continue;
            }

            FillCentres(pixels, y - y0, Math.Max(a1, a2), Math.Min(b1, b2), color);
        }
    }

    private void DrawRing(RingShape ring, int y0, int from, int to, Span<uint> pixels)
    {
        var s = _view.Scale;
        var cx = (ring.CenterX * s) - _view.OffsetX;
        var cy = (ring.CenterY * s) - _view.OffsetY;
        var r = ring.Radius * s;
        var w = Math.Max(ring.Width * s, 1);
        var outer = r + (w / 2);
        var inner = r - (w / 2);
        var color = ring.Color.Rgba;
        for (var y = from; y < to; y++)
        {
            var dy = y + 0.5 - cy;
            var o2 = (outer * outer) - (dy * dy);
            if (o2 < 0)
            {
                continue;
            }

            var xo = Math.Sqrt(o2);
            if (inner > Math.Abs(dy))
            {
                var xi = Math.Sqrt((inner * inner) - (dy * dy));
                FillCentres(pixels, y - y0, cx - xo, cx - xi, color);
                FillCentres(pixels, y - y0, cx + xi, cx + xo, color);
            }
            else
            {
                FillCentres(pixels, y - y0, cx - xo, cx + xo, color);
            }
        }
    }

    private void DrawRamp(RampShape ramp, int y0, int from, int to, Span<uint> pixels)
    {
        var (ys, ye) = MapSpan(ramp.Rect.Y, ramp.Rect.Bottom, _view.OffsetY);
        var (xs, xe) = MapSpan(ramp.Rect.X, ramp.Rect.Right, _view.OffsetX);
        var level = Math.Clamp(ramp.Level, 0, 1);
        var width = _view.Width;
        var x0 = Math.Max(xs, 0);
        var x1 = Math.Min(xe, width);
        var y1 = Math.Min(to, ye);
        if (x1 <= x0)
        {
            return;
        }

        // A horizontal ramp has the same colours on every row: worked out once per band, then copied (a 16384 px hue sweep was 7x slower per pixel).
        uint[]? line = null;
        if (!ramp.Vertical)
        {
            line = new uint[x1 - x0];
            for (var x = x0; x < x1; x++)
            {
                line[x - x0] = RampColor(ramp.Kind, Fraction(x, xs, xe), level);
            }
        }

        for (var y = Math.Max(from, ys); y < y1; y++)
        {
            var target = pixels.Slice(((y - y0) * width) + x0, x1 - x0);
            if (line is not null)
            {
                line.CopyTo(target);
            }
            else
            {
                target.Fill(RampColor(ramp.Kind, Fraction(y, ys, ye), level));
            }
        }
    }

    private static double Fraction(int i, int start, int end) => end - start <= 1 ? 0 : (double)(i - start) / (end - start - 1);

    private static uint RampColor(RampKind kind, double t, double level)
    {
        if (kind == RampKind.Grey)
        {
            var v = (byte)Math.Clamp((int)Math.Round(t * level * 255), 0, 255);
            return new PatternColor(v, v, v).Rgba;
        }

        return PatternColor.FromHsv(t * 360, 1, level).Rgba;
    }

    /// <summary>The output columns [start, end) that canvas x from a to b can touch, inside the view.</summary>
    private (int Start, int End) Columns(double a, double b)
    {
        var s = _view.Scale;
        var start = Math.Max(0, (int)Math.Floor((a * s) - _view.OffsetX) - 1);
        var end = Math.Min(_view.Width, (int)Math.Ceiling((b * s) - _view.OffsetX) + 1);
        return (start, end);
    }

    /// <summary>
    /// Text (decision M5b-4): each glyph mask is sampled bilinearly at the canvas point under the output pixel's centre, so at scale 1 with whole-pixel
    /// placement the mask is copied exactly, and zoomed previews stay smooth.
    /// </summary>
    private void DrawGlyphRun(GlyphRunShape run, int y0, int from, int to, Span<uint> pixels)
    {
        var opacity = Math.Clamp(run.Opacity, 0, 1);
        if (opacity <= 0 || run.Glyphs.Count == 0)
        {
            return;
        }

        var s = _view.Scale;
        var width = _view.Width;
        for (var y = from; y < to; y++)
        {
            var cy = (y + 0.5 + _view.OffsetY) / s;
            var row = (y - y0) * width;
            foreach (var g in run.Glyphs)
            {
                var m = g.Mask;
                if (m.Width == 0 || m.Height == 0)
                {
                    continue;
                }

                var gx = run.X + g.X + m.OffsetX;
                var gy = run.Baseline + m.OffsetY;
                var fy = cy - gy - 0.5;
                if (fy <= -1 || fy >= m.Height)
                {
                    continue;
                }

                var (xs, xe) = Columns(gx - 1, gx + m.Width + 1);
                for (var x = xs; x < xe; x++)
                {
                    var fx = ((x + 0.5 + _view.OffsetX) / s) - gx - 0.5;
                    var a = SampleAlpha(m, fx, fy);
                    if (a > 0)
                    {
                        pixels[row + x] = Blend(pixels[row + x], run.Color, a / 255.0 * opacity);
                    }
                }
            }
        }
    }

    private static double SampleAlpha(GlyphMask m, double fx, double fy)
    {
        var x0 = (int)Math.Floor(fx);
        var y0 = (int)Math.Floor(fy);
        var tx = fx - x0;
        var ty = fy - y0;
        double A(int x, int y) => x < 0 || y < 0 || x >= m.Width || y >= m.Height ? 0 : m.Alpha[(y * m.Width) + x];
        var top = (A(x0, y0) * (1 - tx)) + (A(x0 + 1, y0) * tx);
        var bottom = (A(x0, y0 + 1) * (1 - tx)) + (A(x0 + 1, y0 + 1) * tx);
        return (top * (1 - ty)) + (bottom * ty);
    }

    /// <summary>A logo (decision M5b-4): sampled bilinearly in premultiplied colour (so transparent edges do not darken), blended by its alpha.</summary>
    private void DrawImage(ImageShape shape, int y0, int from, int to, Span<uint> pixels)
    {
        if (!(shape.Scale > 0))
        {
            return;
        }

        var s = _view.Scale;
        var width = _view.Width;
        var image = shape.Image;
        var (xs, xe) = Columns(shape.X, shape.X + shape.Width);
        for (var y = from; y < to; y++)
        {
            var cy = (y + 0.5 + _view.OffsetY) / s;
            if (cy < shape.Y || cy >= shape.Y + shape.Height)
            {
                continue;
            }

            var fy = ((cy - shape.Y) / shape.Scale) - 0.5;
            var row = (y - y0) * width;
            for (var x = xs; x < xe; x++)
            {
                var cx = (x + 0.5 + _view.OffsetX) / s;
                if (cx < shape.X || cx >= shape.X + shape.Width)
                {
                    continue;
                }

                var fx = ((cx - shape.X) / shape.Scale) - 0.5;
                var (r, g, b, a) = SampleImage(image, fx, fy);
                if (a > 0.5)
                {
                    var color = new PatternColor(ToByte(r / a * 255), ToByte(g / a * 255), ToByte(b / a * 255));
                    pixels[row + x] = Blend(pixels[row + x], color, a / 255.0);
                }
            }
        }
    }

    private static byte ToByte(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

    /// <summary>Premultiplied channels (0..255 * alpha fraction) and alpha (0..255) at an image point; edges clamp to the nearest pixel.</summary>
    private static (double R, double G, double B, double A) SampleImage(PatternImage image, double fx, double fy)
    {
        fx = Math.Clamp(fx, 0, image.Width - 1);
        fy = Math.Clamp(fy, 0, image.Height - 1);
        var x0 = (int)Math.Floor(fx);
        var y0 = (int)Math.Floor(fy);
        var x1 = Math.Min(x0 + 1, image.Width - 1);
        var y1 = Math.Min(y0 + 1, image.Height - 1);
        var tx = fx - x0;
        var ty = fy - y0;
        double r = 0, g = 0, b = 0, a = 0;
        void Add(int x, int y, double w)
        {
            if (w <= 0)
            {
                return;
            }

            var i = ((y * image.Width) + x) * 4;
            var pa = image.Rgba[i + 3] / 255.0;
            r += image.Rgba[i] * pa * w;
            g += image.Rgba[i + 1] * pa * w;
            b += image.Rgba[i + 2] * pa * w;
            a += image.Rgba[i + 3] * w;
        }

        Add(x0, y0, (1 - tx) * (1 - ty));
        Add(x1, y0, tx * (1 - ty));
        Add(x0, y1, (1 - tx) * ty);
        Add(x1, y1, tx * ty);
        return (r, g, b, a);
    }

    /// <summary>Paints <paramref name="color"/> with <paramref name="alpha"/> over the pixel (straight alpha, so it also works on a transparent background).</summary>
    private static uint Blend(uint dst, PatternColor color, double alpha)
    {
        if (alpha >= 1)
        {
            return color.Rgba;
        }

        var da = (dst >> 24) / 255.0;
        var oa = alpha + (da * (1 - alpha));
        if (oa <= 0)
        {
            return 0;
        }

        byte Mix(byte s, uint d) => (byte)Math.Clamp((int)Math.Round(((s * alpha) + ((d & 0xFF) * da * (1 - alpha))) / oa), 0, 255);
        var r = Mix(color.R, dst);
        var g = Mix(color.G, dst >> 8);
        var b = Mix(color.B, dst >> 16);
        var a = (uint)Math.Clamp((int)Math.Round(oa * 255), 0, 255);
        return r | ((uint)g << 8) | ((uint)b << 16) | (a << 24);
    }

    /// <summary>Fills the pixels of one row whose centres lie in [a, b].</summary>
    private void FillCentres(Span<uint> pixels, int rowIndex, double a, double b, uint color)
    {
        if (b < a)
        {
            return;
        }

        var x0 = (int)Math.Ceiling(Math.Max(a - 0.5, -1));
        var x1 = (int)Math.Floor(Math.Min(b - 0.5, _view.Width)) + 1;
        FillSpan(pixels, rowIndex, x0, x1, color);
    }

    /// <summary>The x interval where lo &lt;= k * x + m &lt;= hi; false when there is none.</summary>
    private static bool Solve(double k, double m, double lo, double hi, out double a, out double b)
    {
        if (Math.Abs(k) < 1e-12)
        {
            a = double.NegativeInfinity;
            b = double.PositiveInfinity;
            return m >= lo && m <= hi;
        }

        var p = (lo - m) / k;
        var q = (hi - m) / k;
        (a, b) = p <= q ? (p, q) : (q, p);
        return true;
    }

    private readonly record struct Entry(PatternShape Shape, int Top, int Bottom);
}
