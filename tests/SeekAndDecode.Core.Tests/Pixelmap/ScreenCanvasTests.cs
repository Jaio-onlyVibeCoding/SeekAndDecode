using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Pixelmap;

/// <summary>The Screen Builder model (spec/56, decision M5c-1): canvas and overlaps, best fit, zones, statistics, blend masks, pattern pixels.</summary>
public class ScreenCanvasTests
{
    private static readonly ScreenOverlays NoOverlays = new()
    {
        Ids = false, Outlines = false, CentreLines = false, Crosses = false, Grid = false, Circles = false, Diagonals = false, Name = false, Stats = false,
    };

    private static ScreenLayout Array(int cols, int rows, int pw, int ph, double oh, double ov) => new()
    {
        Name = "Test",
        Columns = cols,
        Rows = rows,
        ProjectorWidth = pw,
        ProjectorHeight = ph,
        OverlapH = oh,
        OverlapV = ov,
        Overlays = NoOverlays,
        Shadow = false,
    };

    private static ScreenLayout Fit(int cols, int rows, int pw, int ph, int tw, int th) =>
        Array(cols, rows, pw, ph, 0, 0) with { Mode = ScreenMode.FitToTarget, TargetWidth = tw, TargetHeight = th };

    private static Func<int, int, PatternColor> Render(PatternScene scene, PatternView? view = null)
    {
        view ??= PatternView.Native(scene);
        var px = new PatternRasterizer(scene, view).RenderAll();
        return (x, y) =>
        {
            var i = ((y * view.Width) + x) * 4;
            return new PatternColor(px[i], px[i + 1], px[i + 2]);
        };
    }

    private static IEnumerable<LedProblem> Errors(ScreenCanvas c) => c.Problems.Where(p => p.IsError);

    private static IEnumerable<LedProblem> Warnings(ScreenCanvas c) => c.Problems.Where(p => !p.IsError);

    [Fact]
    public void Default_layout_is_two_full_hd_projectors_with_a_15_percent_blend()
    {
        var c = ScreenCanvas.Build(new ScreenLayout());

        Assert.Equal((3552, 1080), (c.Width, c.Height));
        Assert.Equal(288, c.Horizontal.Overlap);
        Assert.Equal(0, c.Vertical.Overlap);
        Assert.Empty(c.Problems);
        Assert.Equal(["P1", "P2"], c.Projectors.Select(p => p.Id));
        Assert.Equal(new PixelRect(1632, 0, 1920, 1080), c.Projectors[1].Rect);
    }

    [Fact]
    public void From_projectors_the_canvas_is_columns_times_width_minus_the_overlaps()
    {
        var c = ScreenCanvas.Build(Array(3, 2, 1920, 1080, 192, 108));

        Assert.Empty(Errors(c));
        Assert.Equal((5376, 2052), (c.Width, c.Height));
        Assert.Equal(6, c.Projectors.Count);
        var p5 = c.Projectors[4];
        Assert.Equal(("P5", "P05", 1, 1), (p5.Id, p5.FileId, p5.Column, p5.Row));
        Assert.Equal(new PixelRect(1728, 972, 1920, 1080), p5.Rect);
    }

    [Fact]
    public void Portrait_swaps_the_projector_sides()
    {
        var c = ScreenCanvas.Build(Array(3, 1, 1920, 1080, 10, 0) with { Orientation = ProjectorOrientation.Portrait, OverlapUnit = OverlapUnit.Percent });

        Assert.Equal((1080, 1920), (c.ProjectorWidth, c.ProjectorHeight));
        Assert.Equal(108, c.Horizontal.Overlap);
        Assert.Equal((3024, 1920), (c.Width, c.Height));
    }

    [Theory]
    [InlineData(15.0, 288)]
    [InlineData(10.01, 192)]
    [InlineData(12.5, 240)]
    [InlineData(50.0, 960)]
    public void A_percent_overlap_is_rounded_to_whole_pixels(double percent, int pixels)
    {
        var c = ScreenCanvas.Build(Array(2, 1, 1920, 1080, percent, 0) with { OverlapUnit = OverlapUnit.Percent });

        Assert.Equal(pixels, c.Horizontal.Overlap);
        Assert.Empty(Errors(c));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(961)]
    public void An_overlap_outside_zero_to_half_the_image_is_an_error(double overlap)
    {
        var c = ScreenCanvas.Build(Array(2, 1, 1920, 1080, overlap, 0));

        var e = Assert.Single(Errors(c));
        Assert.Equal("OverlapH", e.Field);
        Assert.Contains("0 to 960 px", e.Message, StringComparison.Ordinal);
        Assert.False(c.CanRender);
        Assert.Empty(c.Projectors);
    }

    [Fact]
    public void One_projector_on_an_axis_ignores_the_overlap_and_gives_no_warning()
    {
        var c = ScreenCanvas.Build(Array(1, 1, 1920, 1080, 5000, 5000));

        Assert.Empty(c.Problems);
        Assert.Equal((1920, 1080), (c.Width, c.Height));
        Assert.Equal((0, 0), (c.Horizontal.Overlap, c.Vertical.Overlap));
    }

    [Theory]
    [InlineData(96, "below 10%")]
    [InlineData(0, "below 10%")]
    [InlineData(576, "above 25%")]
    public void Overlaps_under_10_or_over_25_percent_are_warnings(double overlap, string text)
    {
        var c = ScreenCanvas.Build(Array(2, 1, 1920, 1080, overlap, 0));

        var w = Assert.Single(Warnings(c));
        Assert.Equal("OverlapH", w.Field);
        Assert.Contains(text, w.Message, StringComparison.Ordinal);
        Assert.True(c.CanRender);
    }

    [Theory]
    [InlineData(2, 3648, 192, 3648, 0)]
    [InlineData(2, 3649, 191, 3649, 0)]
    [InlineData(3, 5377, 192, 5376, 1)] // exact 191.5: the nearest valid whole pixel, 1 px missing
    [InlineData(2, 7000, 0, 3840, 3160)] // even without overlap the projectors are too few
    [InlineData(2, 2000, 960, 2880, -880)] // at most half the image: 880 px in excess
    [InlineData(1, 2000, 0, 1920, 80)]
    public void Fit_to_target_solves_the_overlap_and_shows_the_residual(int cols, int target, int overlap, int canvas, int residual)
    {
        var c = ScreenCanvas.Build(Fit(cols, 1, 1920, 1080, target, 1080));

        Assert.Equal((overlap, canvas, residual), (c.Horizontal.Overlap, c.Width, c.Horizontal.Residual));
        Assert.Empty(Errors(c));
        var fit = Warnings(c).Where(p => p.Field == "TargetWidth").ToList();
        if (residual == 0)
        {
            Assert.Empty(fit);
        }
        else
        {
            var w = Assert.Single(fit);
            Assert.Contains($"{Math.Abs(residual)} px {(residual > 0 ? "less" : "more")} than the target", w.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Fit_to_target_works_on_both_axes()
    {
        var c = ScreenCanvas.Build(Fit(3, 2, 1920, 1080, 5376, 2052));

        Assert.Equal((192, 108), (c.Horizontal.Overlap, c.Vertical.Overlap));
        Assert.Equal((0, 0), (c.Horizontal.Residual, c.Vertical.Residual));
    }

    [Theory]
    [InlineData(0, 1, 1920, 1080, "Columns")]
    [InlineData(17, 1, 1920, 1080, "Columns")]
    [InlineData(1, 17, 1920, 1080, "Rows")]
    [InlineData(1, 1, 15, 1080, "ProjectorWidth")]
    [InlineData(1, 1, 1920, 16385, "ProjectorHeight")]
    public void Sizes_out_of_range_are_errors_never_exceptions(int cols, int rows, int pw, int ph, string field)
    {
        var c = ScreenCanvas.Build(Array(cols, rows, pw, ph, 0, 0));

        Assert.Contains(Errors(c), p => p.Field == field);
        Assert.False(c.CanRender);
        var scene = c.Scene(FakeGlyphs.Instance);
        Assert.Empty(scene.Shapes);
    }

    [Fact]
    public void A_canvas_over_16384_px_is_an_error()
    {
        var c = ScreenCanvas.Build(Array(16, 1, 3840, 2160, 0, 0));

        var e = Assert.Single(Errors(c));
        Assert.Contains("61440 px wide", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(10)]
    public void A_grid_cell_too_small_is_an_error(int cell)
    {
        var c = ScreenCanvas.Build(Array(8, 1, 2048, 1080, 0, 0) with { CellSize = cell });

        Assert.Contains(Errors(c), p => p.Field == "CellSize");
    }

    [Fact]
    public void Zones_tile_the_canvas_as_single_double_and_quadruple()
    {
        var c = ScreenCanvas.Build(Array(3, 2, 1920, 1080, 192, 108));

        Assert.Equal(15, c.Zones.Count);
        Assert.Equal((long)c.Width * c.Height, c.Zones.Sum(z => (long)z.Rect.Width * z.Rect.Height));
        var quads = c.Zones.Where(z => z.Kind == ZoneKind.Four).ToList();
        Assert.Equal(2, quads.Count);
        Assert.Equal(new PixelRect(1728, 972, 192, 108), quads[0].Rect);
        Assert.Equal([0, 1, 3, 4], quads[0].Projectors);
        Assert.Equal(7, c.Zones.Count(z => z.Kind == ZoneKind.Two));
        Assert.Equal(6, c.Zones.Count(z => z.Kind == ZoneKind.One));

        var plain = ScreenCanvas.Build(Array(2, 1, 1920, 1080, 0, 0));
        Assert.All(plain.Zones, z => Assert.Equal(ZoneKind.One, z.Kind));
    }

    [Fact]
    public void Statistics_count_the_redundant_pixels_and_the_density()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 1920, 1080, 192, 0) with { ScreenWidthM = 3.648 });
        var s = c.Stats();

        Assert.Equal(4_147_200, s.TotalPixels);
        Assert.Equal(207_360, s.RedundantPixels);
        Assert.Equal(1000, s.PixelsPerMetre!.Value, 6);
        Assert.Equal("3648x1080 - 2x1 Projectors 1920x1080 - Overlap 192x0 px - 1000 px/m", s.Text);

        var big = ScreenCanvas.Build(Array(3, 2, 1920, 1080, 192, 108)).Stats();
        Assert.Equal(12_441_600 - (5376L * 2052), big.RedundantPixels);
        Assert.Null(big.PixelsPerMetre);
    }

    [Fact]
    public void File_names_follow_the_screen_name()
    {
        var c = ScreenCanvas.Build(new ScreenLayout());
        Assert.Equal("Screen 1_3552x1080.png", c.CanvasFileName);
        Assert.Equal("Screen 1_P01.png", c.ProjectorFileName(0));
        Assert.Equal("Screen 1_P12_mask.png", c.MaskFileName(11));

        var empty = ScreenCanvas.Build(new ScreenLayout { Name = "  ", Columns = 1 });
        Assert.Equal("Screen_1920x1080.png", empty.CanvasFileName);
        Assert.Equal("a_b_P01.png", ScreenCanvas.Build(new ScreenLayout { Name = "a/b" }).ProjectorFileName(0));
    }

    [Fact]
    public void Normalize_repairs_stored_values()
    {
        var bad = new ScreenLayout
        {
            Name = null!,
            Orientation = (ProjectorOrientation)9,
            OverlapUnit = (OverlapUnit)9,
            OverlapH = double.NaN,
            Mode = (ScreenMode)9,
            ScreenWidthM = -2,
            Background = (ScreenBackground)99,
            Brightness = 70,
            SolidColor = "red",
            CellSize = 0,
            Overlays = null!,
            TextColor = "",
            Curve = (BlendCurve)7,
            Gamma = 5,
        };

        var n = ScreenCanvas.Normalize(bad);

        Assert.Equal("", n.Name);
        Assert.Equal((ProjectorOrientation.Landscape, OverlapUnit.Pixels, ScreenMode.FromProjectors), (n.Orientation, n.OverlapUnit, n.Mode));
        Assert.Equal(0, n.OverlapH);
        Assert.Null(n.ScreenWidthM);
        Assert.Equal((ScreenBackground.Zones, 100, "#1E5AA8", 120), (n.Background, n.Brightness, n.SolidColor, n.CellSize));
        Assert.NotNull(n.Overlays);
        Assert.Equal("#DCB422", n.TextColor);
        Assert.Equal((BlendCurve.Gamma, 2.2), (n.Curve, n.Gamma));
        Assert.Equal(new ScreenLayout(), ScreenCanvas.Normalize(null));
    }

    // ---- Blend masks ----

    [Fact]
    public void Edge_weights_ramp_across_the_band_and_neighbours_sum_to_one()
    {
        Assert.Equal([0.875, 0.625, 0.375, 0.125], Enumerable.Range(12, 4).Select(i => ScreenCanvas.EdgeWeight(i, 16, 4, false, true)));
        Assert.Equal([0.125, 0.375, 0.625, 0.875], Enumerable.Range(0, 4).Select(i => ScreenCanvas.EdgeWeight(i, 16, 4, true, false)));
        Assert.Equal(1, ScreenCanvas.EdgeWeight(0, 16, 4, false, true));
        Assert.Equal(1, ScreenCanvas.EdgeWeight(15, 16, 4, true, false));
        Assert.Equal(1, ScreenCanvas.EdgeWeight(3, 16, 0, true, true));
    }

    [Theory]
    [InlineData(1.0, BlendCurve.Gamma, 255)]
    [InlineData(0.0, BlendCurve.Gamma, 0)]
    [InlineData(0.5, BlendCurve.Linear, 128)]
    [InlineData(0.5, BlendCurve.Gamma, 186)] // 0.5 ^ (1 / 2.2) = 0.7297
    [InlineData(0.125, BlendCurve.Linear, 32)]
    [InlineData(0.875, BlendCurve.Linear, 223)]
    public void Mask_values_follow_the_curve(double weight, BlendCurve curve, byte value) =>
        Assert.Equal(value, ScreenCanvas.Encode(weight, curve, 2.2));

    [Fact]
    public void Mask_of_a_two_by_two_array_has_white_outer_edges_and_a_multiplied_corner()
    {
        var c = ScreenCanvas.Build(Array(2, 2, 16, 16, 4, 4) with { Curve = BlendCurve.Linear });

        Assert.Equal(255, c.MaskValue(0, 0, 0)); // outer corner of P1
        Assert.Equal(255, c.MaskValue(0, 11, 0)); // just before the band
        Assert.Equal(223, c.MaskValue(0, 12, 0)); // 0.875
        Assert.Equal(195, c.MaskValue(0, 12, 12)); // 0.875 * 0.875 = 0.7656
        Assert.Equal(32, c.MaskValue(3, 0, 15)); // P4: 0.125 across, bottom edge of the canvas is white
        Assert.Equal(255, c.MaskValue(3, 15, 15));
    }

    [Theory]
    [InlineData(2.2)]
    [InlineData(2.6)]
    public void A_gamma_mask_follows_the_chosen_gamma_in_a_band_and_where_bands_cross(double gamma)
    {
        var c = ScreenCanvas.Build(Array(2, 2, 16, 16, 4, 4) with { Curve = BlendCurve.Gamma, Gamma = gamma });

        Assert.Equal(ScreenCanvas.Encode(0.875 * 0.875, BlendCurve.Gamma, gamma), c.MaskValue(0, 12, 12));
        Assert.Equal(ScreenCanvas.Encode(0.875, BlendCurve.Gamma, gamma), c.MaskValue(0, 12, 0));
    }

    [Fact]
    public void Portrait_crops_and_masks_have_the_turned_size_and_the_band_along_the_new_width()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 32, 16, 4, 0) with { Orientation = ProjectorOrientation.Portrait, Curve = BlendCurve.Linear });

        Assert.Equal((28, 32), (c.Width, c.Height));
        var mask = c.MaskPng(0);
        Assert.Equal((16, 32), (mask.Width, mask.Height));
        var crop = c.CropPng(c.Scene(), 1);
        Assert.Equal((16, 32), (crop.Width, crop.Height));
        Assert.Equal(255, c.MaskValue(0, 11, 31));
        Assert.Equal(223, c.MaskValue(0, 12, 31)); // 0.875, the band runs along the 16 px width
        Assert.Equal(32, c.MaskValue(1, 0, 0));
    }

    [Fact]
    public void Overlap_of_half_the_image_with_three_projectors_still_tiles_and_sums_to_one()
    {
        var c = ScreenCanvas.Build(Array(3, 1, 40, 30, 20, 0));

        Assert.Empty(Errors(c));
        Assert.Equal(80, c.Width);
        Assert.Equal((long)c.Width * c.Height, c.Zones.Sum(z => (long)z.Rect.Width * z.Rect.Height));
        for (var x = 0; x < c.Width; x++)
        {
            var sum = c.Projectors.Where(p => p.Rect.Contains(x + 0.5, 0.5)).Sum(p => c.MaskWeight(p.Index, x - p.Rect.X, 0));
            Assert.Equal(1.0, sum, 9);
        }
    }

    [Theory]
    [InlineData(288, 1920, "15")]
    [InlineData(191, 1920, "9.95")]
    [InlineData(0, 1920, "0")]
    [InlineData(960, 1920, "50")]
    [InlineData(1, 16384, "0.006")]
    public void A_pixel_overlap_becomes_the_shortest_percent_that_gives_it_back(int pixels, int side, string percent)
    {
        var p = ScreenLayout.OverlapPercent(pixels, side);

        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), p);
        Assert.Equal(pixels, ScreenLayout.OverlapPixels((double)p, side));
    }

    [Theory]
    [InlineData(1920)]
    [InlineData(1080)]
    [InlineData(3840)]
    [InlineData(16384)]
    public void Every_pixel_overlap_survives_the_switch_to_percent_and_back(int side)
    {
        for (var pixels = 0; pixels <= side / 2; pixels++)
        {
            var p = ScreenLayout.OverlapPercent(pixels, side);
            Assert.True(decimal.Round(p, ScreenLayout.MaxPercentDecimals) == p, $"{pixels} px on {side}: {p}%");
            Assert.Equal(pixels, ScreenLayout.OverlapPixels((double)p, side));
            Assert.Equal(pixels, ScreenCanvas.Build(Array(2, 1, side, 1080, (double)p, 0) with { OverlapUnit = OverlapUnit.Percent }).Horizontal.Overlap);
        }
    }

    [Fact]
    public void A_percent_overlap_error_names_the_percent_limit_too()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 1920, 1080, 60, 0) with { OverlapUnit = OverlapUnit.Percent });

        Assert.Contains(Errors(c), p => p.Message == "The horizontal overlap must be 0 to 960 px (0 to 50%) (half the projector image).");
    }

    [Fact]
    public void Light_of_all_projectors_sums_to_one_on_every_canvas_pixel()
    {
        var c = ScreenCanvas.Build(Array(3, 2, 40, 30, 8, 7));

        for (var y = 0; y < c.Height; y++)
        {
            for (var x = 0; x < c.Width; x++)
            {
                var sum = c.Projectors.Where(p => p.Rect.Contains(x + 0.5, y + 0.5)).Sum(p => c.MaskWeight(p.Index, x - p.Rect.X, y - p.Rect.Y));
                Assert.Equal(1.0, sum, 9);
            }
        }
    }

    [Fact]
    public void Mask_png_is_8_bit_greyscale_at_the_projector_size()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 64, 32, 3, 0));
        using var ms = new MemoryStream();

        c.WriteMaskPng(1, ms, null, TestContext.Current.CancellationToken);
        var png = PngImage.Read(ms.ToArray());

        Assert.True(png.IsGrey);
        Assert.Equal((64, 32), (png.Width, png.Height));
        Assert.Equal((186, 186, 186), png.At(1, 10)); // middle of a 3 px band: weight 0.5, gamma 2.2
        Assert.Equal((255, 255, 255), png.At(63, 31));
        Assert.Equal(c.MaskValue(1, 0, 0), png.At(0, 0).R);
    }

    [Fact]
    public void Mask_writing_can_be_cancelled()
    {
        var c = ScreenCanvas.Build(new ScreenLayout());
        using var ms = new MemoryStream();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => c.WriteMaskPng(0, ms, null, cts.Token));
    }

    // ---- Pattern ----

    [Fact]
    public void Zones_background_colours_single_double_and_quadruple_zones()
    {
        var c = ScreenCanvas.Build(Array(2, 2, 64, 48, 8, 6));
        var px = Render(c.Scene());

        Assert.Equal(ScreenCanvas.SingleZoneColor, px(5, 5));
        Assert.Equal(ScreenCanvas.DoubleZoneColor, px(58, 5));
        Assert.Equal(ScreenCanvas.DoubleZoneColor, px(5, 44));
        Assert.Equal(ScreenCanvas.QuadZoneColor, px(58, 44));

        var dim = Render(ScreenCanvas.Build(Array(2, 2, 64, 48, 8, 6) with { Brightness = 50 }).Scene());
        Assert.Equal(LedCanvas.Dim(ScreenCanvas.DoubleZoneColor, 50), dim(58, 5));
    }

    [Fact]
    public void Projector_colours_background_averages_the_covering_projectors()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 64, 48, 8, 0) with { Background = ScreenBackground.ProjectorColours });
        var px = Render(c.Scene());
        var a = ScreenCanvas.ProjectorColors[0];
        var b = ScreenCanvas.ProjectorColors[1];

        Assert.Equal(a, px(5, 5));
        Assert.Equal(b, px(100, 5));
        Assert.Equal(new PatternColor((byte)Math.Round((a.R + b.R) / 2.0), (byte)Math.Round((a.G + b.G) / 2.0), (byte)Math.Round((a.B + b.B) / 2.0)), px(58, 5));
    }

    [Fact]
    public void Neighbouring_projectors_never_share_a_colour()
    {
        var c = ScreenCanvas.Build(Array(16, 16, 16, 16, 0, 0) with { CellSize = 16 });
        foreach (var p in c.Projectors)
        {
            foreach (var q in c.Projectors.Where(q => q != p && Math.Abs(q.Column - p.Column) <= 1 && Math.Abs(q.Row - p.Row) <= 1))
            {
                Assert.NotEqual(p.Color, q.Color);
            }
        }
    }

    [Fact]
    public void Cell_backgrounds_use_the_grid_cell()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 64, 48, 8, 0) with { Background = ScreenBackground.ColourTiles, CellSize = 16, Brightness = 25 });
        var px = Render(c.Scene());

        Assert.Equal(LedCanvas.Dim(new PatternColor(255, 0, 0), 25), px(3, 3));
        Assert.Equal(LedCanvas.Dim(new PatternColor(0, 255, 0), 25), px(20, 3));
        Assert.Equal(px(119, 47), px(113, 33)); // the last, clipped cell is one colour
    }

    [Theory]
    [InlineData(8, 59, 2)] // even band 56..63: the two middle pixels 59, 60
    [InlineData(7, 60, 1)] // odd band 57..63: the middle pixel 60
    public void Centre_lines_sit_on_the_middle_of_each_band(int overlap, int x, int thickness)
    {
        var c = ScreenCanvas.Build(Array(2, 1, 64, 48, overlap, 0) with { Overlays = NoOverlays with { CentreLines = true } });
        var px = Render(c.Scene());

        for (var i = 0; i < thickness; i++)
        {
            Assert.Equal(ScreenCanvas.CentreLineColor, px(x + i, 0));
            Assert.Equal(ScreenCanvas.CentreLineColor, px(x + i, 47));
        }

        Assert.NotEqual(ScreenCanvas.CentreLineColor, px(x - 1, 20));
        Assert.NotEqual(ScreenCanvas.CentreLineColor, px(x + thickness, 20));
    }

    [Fact]
    public void Outlines_draw_each_projector_edge_in_its_colour()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 64, 48, 8, 0) with { Overlays = NoOverlays with { Outlines = true } });
        var px = Render(c.Scene());

        Assert.Equal(ScreenCanvas.ProjectorColors[0], px(0, 20));
        Assert.Equal(ScreenCanvas.ProjectorColors[0], px(63, 20)); // P1's right edge inside the band
        Assert.Equal(ScreenCanvas.ProjectorColors[1], px(56, 20)); // P2's left edge inside the band
        Assert.Equal(ScreenCanvas.ProjectorColors[1], px(119, 20));
        Assert.Equal(ScreenCanvas.DoubleZoneColor, px(60, 20));
    }

    [Fact]
    public void Crosses_mark_each_overlap_zone_and_a_long_band_gets_several()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 64, 64, 8, 0) with { Overlays = NoOverlays with { Crosses = true } });
        var px = Render(c.Scene());

        // Band 56..63 x 0..63: short side 8, so 5 pieces of about 12 px; the first piece 0..11 has its middle at rows 5-6.
        Assert.Equal(ScreenCanvas.CrossColor, px(56, 5));
        Assert.Equal(ScreenCanvas.CrossColor, px(63, 6));
        Assert.Equal(ScreenCanvas.CrossColor, px(59, 2)); // vertical arm on the centre pixels 59-60
        Assert.Equal(ScreenCanvas.DoubleZoneColor, px(57, 9));
        Assert.Equal(ScreenCanvas.SingleZoneColor, px(55, 5)); // never outside the zone
        var marks = Enumerable.Range(0, 64).Count(y => px(56, y) == ScreenCanvas.CrossColor && (y == 0 || px(56, y - 1) != ScreenCanvas.CrossColor));
        Assert.Equal(5, marks);
    }

    [Fact]
    public void Grid_lines_every_cell_and_on_the_last_column_and_row()
    {
        var c = ScreenCanvas.Build(Array(2, 1, 64, 48, 8, 0) with { CellSize = 16, Overlays = NoOverlays with { Grid = true } });
        var px = Render(c.Scene());

        Assert.Equal(ScreenCanvas.GridColor, px(16, 5));
        Assert.Equal(ScreenCanvas.GridColor, px(5, 32));
        Assert.Equal(ScreenCanvas.GridColor, px(119, 5));
        Assert.Equal(ScreenCanvas.GridColor, px(5, 47));
        Assert.NotEqual(ScreenCanvas.GridColor, px(17, 5));
    }

    [Fact]
    public void Ids_stand_in_the_projector_own_part_outside_the_overlap()
    {
        var c = ScreenCanvas.Build(new ScreenLayout { Overlays = NoOverlays with { Ids = true }, Shadow = false });
        var scene = c.Scene(FakeGlyphs.Instance);
        var runs = scene.Shapes.OfType<GlyphRunShape>().ToList();

        Assert.Equal(2, runs.Count);
        // Size 8% of 1080 = 86, margin 26 (no outline); P2's own part starts after the 288 px band at 1920.
        Assert.Equal((26.0, 1946.0), (runs[0].X, runs[1].X));
        var px = Render(scene);
        Assert.Equal(PatternColor.White, px(1950, 60));
    }

    [Fact]
    public void Crop_of_a_projector_is_the_canvas_seen_through_its_rectangle()
    {
        var c = ScreenCanvas.Build(Array(2, 2, 64, 48, 8, 6) with { Overlays = new ScreenOverlays(), CellSize = 16 });
        var scene = c.Scene(FakeGlyphs.Instance);
        var canvas = Render(scene);
        var view = c.CropView(3);
        var crop = Render(scene, view);

        Assert.Equal((56, 42, 64, 48), (view.OffsetX, view.OffsetY, view.Width, view.Height));
        for (var y = 0; y < 48; y++)
        {
            for (var x = 0; x < 64; x++)
            {
                Assert.Equal(canvas(x + 56, y + 42), crop(x, y));
            }
        }

        using var ms = new MemoryStream();
        PatternExporter.WritePng(scene, view, ms, System.IO.Compression.CompressionLevel.Fastest, null, CancellationToken.None);
        var png = PngImage.Read(ms.ToArray());
        Assert.Equal((64, 48), (png.Width, png.Height));
        var (r, g, b) = png.At(10, 10);
        Assert.Equal(crop(10, 10), new PatternColor(r, g, b));
    }

    [Fact]
    public void Every_overlay_renders_without_error_at_the_default_size()
    {
        var c = ScreenCanvas.Build(new ScreenLayout { Columns = 3, Rows = 2, ScreenWidthM = 6 });
        var scene = c.Scene(FakeGlyphs.Instance);

        Assert.Equal((5184, 1998), (scene.Width, scene.Height));
        Assert.Equal(6, scene.Areas.Count);
        Assert.Contains(scene.Shapes, s => s is RingShape);
        Assert.Contains(scene.Shapes, s => s is LineShape);
        Assert.Contains(scene.Shapes, s => s is GlyphRunShape);
    }

    [Fact]
    public void Settings_keep_the_screen_layout_and_the_projector_presets()
    {
        var settings = new AppSettings
        {
            MapBuilder = new MapBuilderSettings
            {
                ScreenCanvas = new ScreenLayout { Name = "Dome", Columns = 4, Mode = ScreenMode.FitToTarget, Gamma = 2.4, ScreenWidthM = 12.5 },
                ProjectorPresets = [new ProjectorPreset(2560, 1600), new ProjectorPreset(2560, 1600), new ProjectorPreset(5, 5)],
            },
        };

        var back = SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!.MapBuilder;

        Assert.Equal(("Dome", 4, ScreenMode.FitToTarget, 2.4, 12.5), (back.ScreenCanvas.Name, back.ScreenCanvas.Columns, back.ScreenCanvas.Mode, back.ScreenCanvas.Gamma, back.ScreenCanvas.ScreenWidthM));
        Assert.Equal([new ProjectorPreset(2560, 1600)], back.ProjectorPresets);
    }
}
