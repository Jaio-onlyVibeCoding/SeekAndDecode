using SeekAndDecode.Core.Pixelmap;

namespace SeekAndDecode.Core.Tests.Pixelmap;

public class PatternEngineTests
{
    private static readonly PatternColor Red = new(255, 0, 0);
    private static readonly PatternColor Blue = new(0, 0, 255);
    private static readonly PatternColor Grey = new(40, 40, 40);

    private static PatternScene Scene(int w, int h, params PatternShape[] shapes) => new(w, h, Grey, shapes, []);

    private static PatternColor At(byte[] rgba, int width, int x, int y)
    {
        var i = ((y * width) + x) * 4;
        Assert.Equal(255, rgba[i + 3]);
        return new PatternColor(rgba[i], rgba[i + 1], rgba[i + 2]);
    }

    private static byte[] Render(PatternScene scene) => new PatternRasterizer(scene, PatternView.Native(scene)).RenderAll();

    [Fact]
    public void Background_fills_every_pixel()
    {
        var px = Render(Scene(16, 16));

        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < 16; x++)
            {
                Assert.Equal(Grey, At(px, 16, x, y));
            }
        }
    }

    [Fact]
    public void Rect_covers_exactly_its_pixels_and_later_shapes_draw_on_top()
    {
        var px = Render(Scene(20, 20, new RectShape(new PixelRect(2, 3, 5, 4), Red), new RectShape(new PixelRect(6, 6, 3, 3), Blue)));

        Assert.Equal(Red, At(px, 20, 2, 3));
        Assert.Equal(Red, At(px, 20, 5, 5));
        Assert.Equal(Grey, At(px, 20, 1, 3));
        Assert.Equal(Grey, At(px, 20, 2, 2));
        Assert.Equal(Grey, At(px, 20, 7, 3)); // x = 7 is the exclusive right edge
        Assert.Equal(Blue, At(px, 20, 6, 6)); // overlap: the later shape wins
        Assert.Equal(Blue, At(px, 20, 8, 8));
        Assert.Equal(Grey, At(px, 20, 9, 9));
    }

    [Fact]
    public void Shapes_outside_the_canvas_are_clipped_without_error()
    {
        var px = Render(Scene(16, 16, new RectShape(new PixelRect(-5, -5, 8, 8), Red), new RectShape(new PixelRect(14, 14, 50, 50), Blue)));

        Assert.Equal(Red, At(px, 16, 0, 0));
        Assert.Equal(Red, At(px, 16, 2, 2));
        Assert.Equal(Grey, At(px, 16, 3, 3));
        Assert.Equal(Blue, At(px, 16, 15, 15));
    }

    [Fact]
    public void Diagonal_line_one_pixel_wide_hits_the_diagonal_pixels()
    {
        var px = Render(Scene(16, 16, new LineShape(0, 0, 16, 16, 1, Red)));

        for (var i = 0; i < 16; i++)
        {
            Assert.Equal(Red, At(px, 16, i, i));
        }

        Assert.Equal(Grey, At(px, 16, 5, 0));
        Assert.Equal(Grey, At(px, 16, 0, 5));
    }

    [Fact]
    public void Horizontal_line_has_its_width_and_square_ends()
    {
        var px = Render(Scene(20, 20, new LineShape(4, 10, 12, 10, 2, Red)));

        Assert.Equal(Red, At(px, 20, 4, 9));
        Assert.Equal(Red, At(px, 20, 11, 10));
        Assert.Equal(Grey, At(px, 20, 3, 9));
        Assert.Equal(Grey, At(px, 20, 12, 9));
        Assert.Equal(Grey, At(px, 20, 6, 8));
        Assert.Equal(Grey, At(px, 20, 6, 11));
    }

    [Fact]
    public void Ring_draws_the_circle_line_and_leaves_the_middle()
    {
        var px = Render(Scene(41, 41, new RingShape(20.5, 20.5, 10, 2, Red)));

        Assert.Equal(Red, At(px, 41, 30, 20)); // right, distance 10
        Assert.Equal(Red, At(px, 41, 10, 20)); // left
        Assert.Equal(Red, At(px, 41, 20, 30)); // bottom
        Assert.Equal(Grey, At(px, 41, 20, 20)); // centre
        Assert.Equal(Grey, At(px, 41, 33, 20)); // outside
    }

    private static GlyphRunShape Run(double x, double baseline, PatternColor color, double opacity, params byte[] alpha2x2) =>
        new(x, baseline, [new PlacedGlyph(0, new GlyphMask(2, 2, 0, -2, 3, alpha2x2))], 2, 0, color, opacity);

    [Fact]
    public void Glyph_run_copies_its_mask_at_scale_one_and_blends_by_alpha()
    {
        // A 2 x 2 mask standing on the baseline y = 5 at x = 3: rows 3 and 4.
        var px = Render(Scene(10, 10, Run(3, 5, Red, 1, 255, 128, 0, 255)));

        Assert.Equal(Red, At(px, 10, 3, 3));
        Assert.Equal(Red, At(px, 10, 4, 4));
        Assert.Equal(Grey, At(px, 10, 3, 4)); // alpha 0
        var half = At(px, 10, 4, 3);
        Assert.InRange(half.R, 145, 150);
        Assert.InRange(half.G, 18, 22);
        Assert.Equal(Grey, At(px, 10, 2, 3));
        Assert.Equal(Grey, At(px, 10, 3, 5));
    }

    [Fact]
    public void Glyph_run_opacity_blends_with_what_is_under_it()
    {
        var px = Render(Scene(10, 10, new RectShape(new PixelRect(0, 0, 10, 10), PatternColor.White), Run(3, 5, PatternColor.Black, 0.5, 255, 255, 255, 255)));

        var c = At(px, 10, 3, 3);
        Assert.InRange(c.R, 126, 129);
        Assert.Equal(c.R, c.G);
    }

    [Fact]
    public void Image_is_placed_one_to_one_scaled_with_its_aspect_and_blended_by_its_alpha()
    {
        // Red, blue / transparent, green at half alpha.
        var image = new PatternImage(2, 2, [255, 0, 0, 255, 0, 0, 255, 255, 0, 0, 0, 0, 0, 255, 0, 128]);

        var one = Render(Scene(10, 10, new ImageShape(2, 3, 1, image)));
        Assert.Equal(Red, At(one, 10, 2, 3));
        Assert.Equal(Blue, At(one, 10, 3, 3));
        Assert.Equal(Grey, At(one, 10, 2, 4));
        var green = At(one, 10, 3, 4);
        Assert.InRange(green.G, 140, 150);
        Assert.InRange(green.R, 18, 22);
        Assert.Equal(Grey, At(one, 10, 4, 3));

        // Scale 3: 6 x 6 pixels, the corners keep the corner colours (edges clamp).
        var big = Render(Scene(12, 12, new ImageShape(0, 0, 3, image)));
        Assert.Equal(Red, At(big, 12, 0, 0));
        Assert.Equal(Blue, At(big, 12, 5, 0));
        Assert.Equal(Grey, At(big, 12, 6, 0));
        Assert.Equal(Grey, At(big, 12, 0, 6));
    }
    [Fact]
    public void Ramps_go_from_black_to_white_and_round_the_hues()
    {
        var px = Render(Scene(16, 16,
            new RampShape(new PixelRect(0, 0, 16, 8), RampKind.Grey, false, 1),
            new RampShape(new PixelRect(0, 8, 16, 8), RampKind.Hue, true, 0.5)));

        Assert.Equal(PatternColor.Black, At(px, 16, 0, 0));
        Assert.Equal(PatternColor.White, At(px, 16, 15, 7));
        Assert.Equal(new PatternColor(128, 0, 0), At(px, 16, 3, 8)); // hue 0 at the top, half brightness
        Assert.Equal(new PatternColor(128, 0, 0), At(px, 16, 3, 15)); // and back to red at the bottom
    }

    [Fact]
    public void Transparent_background_writes_an_rgba_png_with_alpha_zero_outside_the_shapes()
    {
        var scene = Scene(20, 20, new RectShape(new PixelRect(5, 5, 4, 4), Red)) with { Transparent = true };
        using var ms = new MemoryStream();

        PatternExporter.WritePng(scene, ms, null, TestContext.Current.CancellationToken);

        var png = PngImage.Read(ms.ToArray());
        Assert.True(png.HasAlpha);
        Assert.Equal(0, png.Alpha(0, 0));
        Assert.Equal(255, png.Alpha(6, 6));
        Assert.Equal(((byte)255, (byte)0, (byte)0), png.At(6, 6));
    }

    [Fact]
    public void Band_rendering_gives_the_same_pixels_as_one_pass()
    {
        var scene = Scene(37, 53,
            new RectShape(new PixelRect(3, 3, 20, 30), Red),
            new LineShape(0, 0, 37, 53, 3, Blue),
            new RingShape(18, 26, 12, 2, PatternColor.White),
            Run(5, 45, PatternColor.Black, 0.6, 255, 100, 30, 255),
            new ImageShape(20, 40, 2.5, new PatternImage(2, 1, [255, 255, 0, 255, 0, 255, 255, 90])));
        var raster = new PatternRasterizer(scene, PatternView.Native(scene));
        var whole = raster.RenderAll();

        var banded = new uint[37 * 53];
        for (var y = 0; y < 53; y += 7)
        {
            var rows = Math.Min(7, 53 - y);
            var band = new uint[37 * rows];
            raster.RenderRows(y, rows, band);
            band.CopyTo(banded, y * 37);
        }

        Assert.Equal(whole, System.Runtime.InteropServices.MemoryMarshal.AsBytes(banded.AsSpan()).ToArray());
    }

    [Fact]
    public void Zoomed_out_view_keeps_a_one_pixel_border_visible()
    {
        var scene = Scene(400, 400, new RectShape(new PixelRect(100, 0, 1, 400), Red));
        var view = new PatternView(0.1, 0, 0, 40, 40);

        var px = new PatternRasterizer(scene, view).RenderAll();

        Assert.Equal(Red, At(px, 40, 10, 20));
        Assert.Equal(Grey, At(px, 40, 11, 20));
    }

    [Fact]
    public void Zoomed_in_view_with_offset_shows_whole_canvas_pixels_as_blocks()
    {
        var scene = Scene(16, 16, new RectShape(new PixelRect(5, 5, 1, 1), Red));
        var view = new PatternView(4, 16, 16, 16, 16); // canvas pixels 4..8 visible, each 4 x 4

        var px = new PatternRasterizer(scene, view).RenderAll();

        Assert.Equal(Red, At(px, 16, 4, 4));
        Assert.Equal(Red, At(px, 16, 7, 7));
        Assert.Equal(Grey, At(px, 16, 8, 8));
        Assert.Equal(Grey, At(px, 16, 3, 4));
    }

    [Fact]
    public void Png_export_round_trips_every_pixel()
    {
        var scene = Scene(67, 129,
            new RectShape(new PixelRect(0, 0, 30, 60), Red),
            new LineShape(0, 129, 67, 0, 2, Blue),
            Run(2, 100, PatternColor.White, 1, 255, 128, 64, 0),
            new ImageShape(40, 10, 1.5, new PatternImage(1, 2, [10, 20, 30, 255, 200, 100, 0, 200])));
        var expected = Render(scene);
        using var ms = new MemoryStream();

        PatternExporter.WritePng(scene, ms, null, TestContext.Current.CancellationToken);

        var png = PngImage.Read(ms.ToArray());
        Assert.Equal(67, png.Width);
        Assert.Equal(129, png.Height);
        Assert.Equal("IHDR", png.Chunks[0]);
        Assert.Equal("IEND", png.Chunks[^1]);
        for (var y = 0; y < 129; y++)
        {
            for (var x = 0; x < 67; x++)
            {
                var (r, g, b) = png.At(x, y);
                Assert.Equal(At(expected, 67, x, y), new PatternColor(r, g, b));
            }
        }
    }

    [Fact]
    public void Png_export_reports_progress_to_one_and_stops_on_cancel()
    {
        var scene = Scene(16, 300);
        var reports = new List<double>();
        using (var ms = new MemoryStream())
        {
            PatternExporter.WritePng(scene, ms, new SyncProgress(reports.Add), TestContext.Current.CancellationToken);
        }

        Assert.Equal(1.0, reports[^1]);
        Assert.True(reports.Count >= 5);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var ms2 = new MemoryStream();
        Assert.Throws<OperationCanceledException>(() => PatternExporter.WritePng(scene, ms2, null, cts.Token));
    }

    [Fact]
    public void Png_writer_refuses_too_many_or_too_few_rows()
    {
        using var ms = new MemoryStream();
        using var png = new PngStreamWriter(ms, 4, 2);
        png.WriteRows(new uint[4], 1);

        Assert.Throws<InvalidOperationException>(png.Finish);
        png.WriteRows(new uint[4], 1);
        Assert.Throws<InvalidOperationException>(() => png.WriteRows(new uint[4], 1));
        png.Finish();
    }

    [Fact]
    public void Colours_parse_hex_and_pick_a_readable_text_colour()
    {
        Assert.True(PatternColor.TryParse("#ff8000", out var c));
        Assert.Equal(new PatternColor(255, 128, 0), c);
        Assert.Equal("#FF8000", c.ToHex());
        Assert.True(PatternColor.TryParse("00FF00", out _));
        Assert.False(PatternColor.TryParse("#12345", out _));
        Assert.False(PatternColor.TryParse(null, out _));
        Assert.Equal(PatternColor.Black, PatternColor.White.Contrasting);
        Assert.Equal(PatternColor.White, new PatternColor(0, 0, 128).Contrasting);
        Assert.Equal(new PatternColor(255, 0, 0), PatternColor.FromHsv(0, 1, 1));
        Assert.Equal(new PatternColor(0, 255, 0), PatternColor.FromHsv(120, 1, 1));
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
