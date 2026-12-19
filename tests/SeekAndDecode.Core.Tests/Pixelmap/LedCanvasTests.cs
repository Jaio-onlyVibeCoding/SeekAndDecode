using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Pixelmap;

/// <summary>The Display Builder model (spec/55, decision M5b-4): displays, numbering, backgrounds, borders, text placement, logos, the hidden canvas.</summary>
public class LedCanvasTests
{
    private static readonly PatternColor Red = new(255, 0, 0);
    private static readonly PatternColor Blue = new(0, 0, 255);

    private static readonly DisplayOverlays NoOverlays = new()
    {
        Borders = false, Numbers = false, Name = false, Info = false, Circle = false, Diagonals = false,
    };

    private static LedDisplayLayout Plain(int tile, int cols, int rows, string solid = "#FF0000") => new()
    {
        Name = "Test",
        TileWidth = tile,
        TileHeight = tile,
        Columns = cols,
        Rows = rows,
        Background = DisplayBackground.Solid,
        SolidColor = solid,
        Overlays = NoOverlays,
    };

    private static LedCanvasLayout One(LedDisplayLayout display) => new() { Displays = [display], Shadow = false };

    private static Func<int, int, PatternColor> Render(PatternScene scene)
    {
        var px = new PatternRasterizer(scene, PatternView.Native(scene)).RenderAll();
        return (x, y) =>
        {
            var i = ((y * scene.Width) + x) * 4;
            return new PatternColor(px[i], px[i + 1], px[i + 2]);
        };
    }

    private static LedResources Fonts(Func<string, PatternImage?>? images = null) => new(FakeGlyphs.Instance, images);

    [Fact]
    public void Building_a_large_canvas_is_cheap_and_a_display_with_an_error_has_no_tiles()
    {
        // 8 displays of 1000 x 1000 tiles: building them must not make 8 million tiles (it runs at every typed value).
        var big = new LedDisplayLayout { TileWidth = 16, TileHeight = 16, Columns = 1000, Rows = 1000 };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var canvas = LedCanvas.Build(new LedCanvasLayout { Displays = [.. Enumerable.Repeat(big, 8)] });
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 100, $"Build took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(1_000_000, canvas.Displays[0].TileCount);
        Assert.Equal(1_000_000, canvas.Displays[0].Tiles.Count);
        Assert.Equal("1000,1000", canvas.Displays[0].Tiles[^1].Number);

        var wrong = LedCanvas.Build(new LedCanvasLayout { Displays = [big with { TileWidth = 128, TileHeight = 128 }] });
        Assert.False(wrong.CanRenderDisplay(0));
        Assert.Equal(0, wrong.Displays[0].TileCount);
        Assert.Empty(wrong.Displays[0].Tiles);
    }

    [Fact]
    public void Default_layout_is_one_display_of_8_by_4_tiles_of_128()
    {
        var canvas = LedCanvas.Build(new LedCanvasLayout());

        var d = Assert.Single(canvas.Displays);
        Assert.Equal((1024, 512), (d.Width, d.Height));
        Assert.Equal(32, d.Tiles.Count);
        Assert.Equal("1,1", d.Tiles[0].Number);
        Assert.Equal("4,8", d.Tiles[^1].Number);
        Assert.Equal(new PixelRect(896, 384, 128, 128), d.Tiles[^1].Rect);
        Assert.Empty(canvas.Problems);
        Assert.Equal("Display 1_1024x512.png", d.DefaultFileName);
        Assert.Equal("1024x512 - 8x4 Tiles", d.Stats().Text);
    }

    [Fact]
    public void Tiles_get_their_colour_and_one_pixel_borders_in_the_chosen_style()
    {
        var plain = Plain(10, 3, 2) with { Overlays = NoOverlays with { Borders = true } };

        var white = Render(LedCanvas.Build(One(plain) with { BorderStyle = BorderStyle.White }).Scene(LedSceneKind.Display));
        Assert.Equal(PatternColor.White, white(0, 0));
        Assert.Equal(PatternColor.White, white(9, 5));
        Assert.Equal(PatternColor.White, white(10, 5));
        Assert.Equal(Red, white(1, 1));
        Assert.Equal(Red, white(8, 8));

        var own = Render(LedCanvas.Build(One(plain) with { BorderStyle = BorderStyle.Color, BorderColor = "#0000FF" }).Scene(LedSceneKind.Display));
        Assert.Equal(Blue, own(15, 0));

        // Alternating: two neighbours have two different colours on their shared edge.
        var alternating = Render(LedCanvas.Build(One(plain)).Scene(LedSceneKind.Display));
        Assert.NotEqual(alternating(9, 5), alternating(10, 5));
    }

    [Fact]
    public void Backgrounds_dim_tile_colours_and_black_draws_nothing()
    {
        var colour = Plain(10, 2, 2) with { Background = DisplayBackground.ColourTiles, Brightness = 25 };
        var px = Render(LedCanvas.Build(One(colour)).Scene(LedSceneKind.Display));
        Assert.Equal(new PatternColor(64, 0, 0), px(2, 2));
        Assert.Equal(new PatternColor(0, 64, 0), px(12, 2));

        var black = Render(LedCanvas.Build(One(Plain(10, 2, 2) with { Background = DisplayBackground.Black })).Scene(LedSceneKind.Display));
        Assert.Equal(PatternColor.Black, black(5, 5));

        // Brightness is only for the tile colours: a solid colour stays as chosen.
        var solid = Render(LedCanvas.Build(One(Plain(10, 2, 2, "#336699") with { Brightness = 25 })).Scene(LedSceneKind.Display));
        Assert.Equal(new PatternColor(0x33, 0x66, 0x99), solid(5, 5));
    }

    [Fact]
    public void Diagonals_and_the_circle_are_white()
    {
        var plain = Plain(20, 2, 2, "#000000") with { Overlays = NoOverlays with { Diagonals = true, Circle = true } };

        var px = Render(LedCanvas.Build(One(plain)).Scene(LedSceneKind.Display));

        Assert.Equal(PatternColor.White, px(10, 10));
        Assert.Equal(PatternColor.White, px(39, 20)); // right end of the circle, radius 19.5
        Assert.Equal(PatternColor.Black, px(5, 20));
    }

    [Theory]
    [InlineData(TileNumbering.ColumnRow, "C1R1", "C3R2")]
    [InlineData(TileNumbering.RowCommaColumn, "1,1", "2,3")]
    [InlineData(TileNumbering.ColumnCommaRow, "1,1", "3,2")]
    [InlineData(TileNumbering.ColumnLetters, "A1", "C2")]
    [InlineData(TileNumbering.RowLetters, "A1", "B3")]
    [InlineData(TileNumbering.Sequential, "1", "6")]
    [InlineData(TileNumbering.Serpentine, "1", "4")]
    public void Numbering_styles_name_the_first_and_last_tile(TileNumbering style, string first, string last)
    {
        var numbers = LedCanvas.Numbers(style, StartCorner.TopLeft, NumberingDirection.Rows, 3, 2);

        Assert.Equal(first, numbers[new TileRef(0, 0)]);
        Assert.Equal(last, numbers[new TileRef(2, 1)]);
    }

    [Fact]
    public void Serpentine_starts_at_the_chosen_corner_and_runs_along_columns()
    {
        var numbers = LedCanvas.Numbers(TileNumbering.Serpentine, StartCorner.BottomRight, NumberingDirection.Columns, 2, 3);

        Assert.Equal("1", numbers[new TileRef(1, 2)]);
        Assert.Equal("3", numbers[new TileRef(1, 0)]);
        Assert.Equal("4", numbers[new TileRef(0, 0)]);
        Assert.Equal("6", numbers[new TileRef(0, 2)]);
        Assert.Equal("AA", LedCanvas.Letters(26));
    }

    [Fact]
    public void Start_corner_and_direction_are_shared_by_every_display()
    {
        var layout = new LedCanvasLayout
        {
            Displays = [Plain(10, 2, 2), Plain(10, 3, 2)],
            Numbering = TileNumbering.Sequential,
            StartCorner = StartCorner.TopRight,
        };

        var canvas = LedCanvas.Build(layout);

        Assert.Equal("1", canvas.Displays[0].TileAt(15, 5)!.Number);
        Assert.Equal("1", canvas.Displays[1].TileAt(25, 5)!.Number);
    }

    [Fact]
    public void Numbers_are_white_top_left_a_fifth_of_the_tile_and_never_wider_than_it()
    {
        var plain = Plain(100, 2, 1, "#000000") with { Overlays = NoOverlays with { Numbers = true } };

        var scene = LedCanvas.Build(One(plain)).Scene(LedSceneKind.Display, Fonts());

        var runs = scene.Shapes.OfType<GlyphRunShape>().ToList();
        Assert.Equal(2, runs.Count);
        Assert.All(runs, r => Assert.Equal(LedCanvas.NumberColor, r.Color));
        Assert.Equal(20, runs[0].Glyphs[0].Mask.Width * 2); // size 20: the fake glyph is half the size wide
        Assert.Equal((3, 3 + 16), ((int)runs[0].X, (int)runs[0].Baseline)); // margin 3, ascent 0.8 x 20
        Assert.Equal(103, (int)runs[1].X);

        // A long number on a narrow tile gets smaller until it fits.
        var narrow = LedCanvas.Build(One(plain with { TileWidth = 40, TileHeight = 200 }) with { Numbering = TileNumbering.ColumnRow })
            .Scene(LedSceneKind.Display, Fonts());
        var fitted = narrow.Shapes.OfType<GlyphRunShape>().First();
        Assert.True(LedCanvas.Measure(FakeGlyphs.Instance, "C1R1", (int)(fitted.Ascent / 0.8), false) <= 40 - 4);
    }

    [Fact]
    public void Without_a_font_no_text_is_drawn()
    {
        var scene = LedCanvas.Build(new LedCanvasLayout()).Scene(LedSceneKind.Display);

        Assert.Empty(scene.Shapes.OfType<GlyphRunShape>());
    }

    [Fact]
    public void The_name_is_bold_centred_on_its_baseline_and_drawn_last_with_its_shadow_under_it()
    {
        var layout = new LedCanvasLayout { Displays = [new LedDisplayLayout { Name = "Main", CornerLogo = new() { On = true, Path = "a.png" } }] };
        var logo = new PatternImage(1, 1, [255, 255, 255, 255]);

        var scene = LedCanvas.Build(layout).Scene(LedSceneKind.Display, Fonts(_ => logo));

        var name = Assert.IsType<GlyphRunShape>(scene.Shapes[^1]);
        var shadow = Assert.IsType<GlyphRunShape>(scene.Shapes[^2]);
        Assert.Equal(4, name.Glyphs.Count);
        Assert.Equal(LedCanvas.NameBaseline(512), (int)name.Baseline);
        var size = LedCanvas.NameSize(512);
        var width = LedCanvas.Measure(FakeGlyphs.Instance, "Main", size, true);
        Assert.Equal(Math.Round((1024 - width) / 2), name.X);
        Assert.Equal(PatternColor.Black, shadow.Color);
        Assert.True(shadow.X > name.X && shadow.Baseline > name.Baseline);
        Assert.Equal(PatternColor.ParseOr(layout.TextColor, PatternColor.White), name.Color);
    }

    [Fact]
    public void A_long_name_is_made_smaller_to_fit_four_fifths_of_the_width()
    {
        var layout = One(new LedDisplayLayout { Name = new string('W', 40), Overlays = NoOverlays with { Name = true } });

        var name = LedCanvas.Build(layout).Scene(LedSceneKind.Display, Fonts()).Shapes.OfType<GlyphRunShape>().Single();

        var size = (int)Math.Round(name.Ascent / 0.8);
        Assert.True(size < LedCanvas.NameSize(512));
        Assert.True(LedCanvas.Measure(FakeGlyphs.Instance, name.Glyphs.Count == 40 ? new string('W', 40) : "", size, true) <= 1024 * 0.8);
    }

    [Fact]
    public void Data_text_has_size_tiles_metres_and_pitch()
    {
        var display = new LedDisplayLayout { TileWidth = 84, TileHeight = 168, Columns = 15, Rows = 4, TileWidthMm = 500, TileHeightMm = 1000 };
        Assert.Equal("1260x672 - 15x4 Tiles - 7.5x4 m - 5.95 PP", LedCanvas.Build(One(display)).Selected.Stats().Text);

        var uneven = display with { TileHeightMm = 900 };
        // The pitch comes from the tile width only (decision M5b-8).
        Assert.Equal("1260x672 - 15x4 Tiles - 7.5x3.6 m - 5.95 PP", LedCanvas.Build(One(uneven)).Selected.Stats().Text);

        var onlyWidth = display with { TileHeightMm = null };
        Assert.Equal("1260x672 - 15x4 Tiles - 5.95 PP", LedCanvas.Build(One(onlyWidth)).Selected.Stats().Text);

        var onlyHeight = display with { TileWidthMm = null };
        Assert.Equal("1260x672 - 15x4 Tiles", LedCanvas.Build(One(onlyHeight)).Selected.Stats().Text);
    }

    [Fact]
    public void Data_text_sits_at_the_bottom_left_in_the_text_colour()
    {
        var layout = One(new LedDisplayLayout { Overlays = NoOverlays with { Info = true } }) with { TextColor = "#00FF00" };

        var run = LedCanvas.Build(layout).Scene(LedSceneKind.Display, Fonts()).Shapes.OfType<GlyphRunShape>().Single();

        Assert.Equal(new PatternColor(0, 255, 0), run.Color);
        Assert.True(run.X < 10);
        Assert.True(run.Baseline + run.Descent <= 512 && run.Baseline > 480);
        Assert.Equal("1024x512 - 8x4 Tiles".Length, run.Glyphs.Count);
    }

    [Fact]
    public void Corner_logos_sit_half_a_tile_from_the_top_left_and_bottom_right_and_scale_from_their_corner()
    {
        var image = new PatternImage(40, 20, new byte[40 * 20 * 4]);
        var display = Plain(100, 8, 4) with { CornerLogo = new DisplayLogo { On = true, Path = "logo.png", Scale = 50 } };

        var shapes = LedCanvas.Build(One(display)).Scene(LedSceneKind.Display, Fonts(p => p == "logo.png" ? image : null)).Shapes.OfType<ImageShape>().ToList();

        Assert.Equal(2, shapes.Count);
        Assert.Equal((50.0, 50.0, 0.5), (shapes[0].X, shapes[0].Y, shapes[0].Scale));
        Assert.Equal((800 - 50 - 20.0, 400 - 50 - 10.0), (shapes[1].X, shapes[1].Y));
    }

    [Fact]
    public void Centre_logo_hangs_under_the_name_centred_and_grows_downwards()
    {
        var image = new PatternImage(100, 50, new byte[100 * 50 * 4]);
        var display = Plain(100, 8, 4) with { CenterLogo = new DisplayLogo { On = true, Path = "c.png", Scale = 200 } };

        var shape = LedCanvas.Build(One(display)).Scene(LedSceneKind.Display, Fonts(_ => image)).Shapes.OfType<ImageShape>().Single();

        Assert.Equal((300.0, 200.0), (shape.X, shape.Width));
        // Under the descenders of the name at its full size (FakeGlyphs: 0.2 x 68 = 13.6, rounded up) plus 2 % of 400.
        Assert.Equal(LedCanvas.NameBaseline(400) + 14 + 8, (int)shape.Y);
        Assert.Equal(LedCanvas.CenterLogoTop(400, FakeGlyphs.Instance), (int)shape.Y);
    }

    [Fact]
    public void A_logo_that_is_off_or_has_no_image_is_not_drawn()
    {
        var display = Plain(100, 2, 2) with
        {
            CornerLogo = new DisplayLogo { On = false, Path = "a.png" },
            CenterLogo = new DisplayLogo { On = true, Path = "missing.png" },
        };

        var scene = LedCanvas.Build(One(display)).Scene(LedSceneKind.Display, Fonts(p => p == "a.png" ? new PatternImage(1, 1, [0, 0, 0, 255]) : null));

        Assert.Empty(scene.Shapes.OfType<ImageShape>());
    }

    [Fact]
    public void Values_out_of_range_are_errors_of_their_display_only()
    {
        var layout = new LedCanvasLayout { Displays = [Plain(10, 3, 2), Plain(128, 200, 1) with { Name = "Big" }, Plain(1, 2, 2)] };

        var canvas = LedCanvas.Build(layout);

        Assert.True(canvas.CanRenderDisplay(0));
        Assert.False(canvas.CanRenderDisplay(1));
        Assert.False(canvas.CanRenderDisplay(2));
        Assert.Contains(canvas.Problems, p => p.Display == 1 && p.Message == "Big: it is 25600 px wide: at most 16384 px.");
        Assert.Contains(canvas.Problems, p => p.Display == 2 && p.Message.Contains("tile width must be 2", StringComparison.Ordinal));
        Assert.False(canvas.CanRender);
        Assert.Empty(canvas.Scene(LedSceneKind.Canvas).Shapes);
    }

    [Fact]
    public void Hidden_canvas_puts_the_displays_side_by_side_top_aligned()
    {
        var layout = new LedCanvasLayout { Displays = [Plain(10, 3, 2), Plain(10, 2, 4, "#0000FF")], Selected = 1 };

        var canvas = LedCanvas.Build(layout);

        Assert.Equal((50, 40), (canvas.Width, canvas.Height));
        Assert.Equal(new PixelRect(30, 0, 20, 40), canvas.Displays[1].Rect);
        Assert.Equal("Canvas_50x40.png", canvas.DefaultFileName);
        var px = Render(canvas.Scene(LedSceneKind.Canvas));
        Assert.Equal(Red, px(29, 0));
        Assert.Equal(Blue, px(30, 39));
        Assert.Equal(PatternColor.Black, px(5, 30)); // under the shorter display

        var alone = canvas.Scene(LedSceneKind.Display);
        Assert.Equal((20, 40), (alone.Width, alone.Height));
        Assert.Equal(Blue, Render(alone)(0, 0));
    }

    [Fact]
    public void A_canvas_too_wide_for_a_png_is_an_error_but_each_display_still_saves()
    {
        var layout = new LedCanvasLayout { Displays = [Plain(128, 100, 1), Plain(128, 100, 1)] };

        var canvas = LedCanvas.Build(layout);

        Assert.False(canvas.CanRender);
        Assert.True(canvas.CanRenderDisplay(0));
        Assert.True(canvas.CanRenderDisplay(1));
        Assert.Contains(canvas.Problems, p => p.Display == -1 && p.Message.Contains("25600 px wide", StringComparison.Ordinal));
    }

    [Fact]
    public void Normalize_repairs_stored_values()
    {
        var bad = new LedCanvasLayout
        {
            Displays = [new LedDisplayLayout
            {
                Name = null!,
                TileWidthMm = -3,
                TileHeightMm = 1e30,
                Background = (DisplayBackground)99,
                Brightness = 70,
                SolidColor = "nope",
                Overlays = null!,
                CornerLogo = new DisplayLogo { On = true, Path = " ", Scale = 5000 },
                CenterLogo = null!,
            }],
            Selected = 9,
            TextColor = "x",
            BorderStyle = (BorderStyle)7,
            Numbering = (TileNumbering)50,
            StartCorner = (StartCorner)9,
        };

        var n = LedCanvas.Normalize(bad);

        var d = Assert.Single(n.Displays);
        Assert.Equal("", d.Name);
        Assert.Null(d.TileWidthMm);
        Assert.Null(d.TileHeightMm);
        Assert.Equal(DisplayBackground.ColourTiles, d.Background);
        Assert.Equal(100, d.Brightness);
        Assert.Equal(new LedDisplayLayout().SolidColor, d.SolidColor);
        Assert.NotNull(d.Overlays);
        Assert.False(d.CornerLogo.On);
        Assert.Null(d.CornerLogo.Path);
        Assert.Equal(100, d.CornerLogo.Scale);
        Assert.NotNull(d.CenterLogo);
        Assert.Equal(0, n.Selected);
        Assert.Equal(new LedCanvasLayout().TextColor, n.TextColor);
        Assert.Equal(BorderStyle.Alternating, n.BorderStyle);
        Assert.Equal(TileNumbering.RowCommaColumn, n.Numbering);
        Assert.Equal(StartCorner.TopLeft, n.StartCorner);
        Assert.Single(LedCanvas.Normalize(new LedCanvasLayout { Displays = [] }).Displays);
        Assert.Equal(64, LedCanvas.Normalize(new LedCanvasLayout { Displays = [.. Enumerable.Repeat(new LedDisplayLayout(), 70)] }).Displays.Count);
    }

    [Fact]
    public void Safe_names_replace_characters_windows_refuses()
    {
        Assert.Equal("A_B_C", LedCanvas.SafeName("A/B:C"));
        Assert.Equal("Display", LedCanvas.SafeName("  .. "));
        var d = LedCanvas.Build(One(new LedDisplayLayout { Name = "  " })).Selected;
        Assert.Equal("Display 1", d.DisplayName);
    }

    [Fact]
    public void Settings_keep_the_displays_and_sixteen_custom_colours()
    {
        var settings = new AppSettings
        {
            MapBuilder = new MapBuilderSettings
            {
                DisplayCanvas = new LedCanvasLayout { Displays = [new LedDisplayLayout { Name = "A", CenterLogo = new() { On = true, Path = @"C:\l.png", Scale = 80 } }] },
                CustomColors = ["#112233", "bad"],
            },
        };

        var back = SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!.MapBuilder;

        Assert.Equal("A", back.DisplayCanvas.Displays[0].Name);
        Assert.Equal((true, @"C:\l.png", 80), (back.DisplayCanvas.Displays[0].CenterLogo.On, back.DisplayCanvas.Displays[0].CenterLogo.Path, back.DisplayCanvas.Displays[0].CenterLogo.Scale));
        Assert.Equal(16, back.CustomColors.Count);
        Assert.Equal("#112233", back.CustomColors[0]);
        Assert.Equal("#FFFFFF", back.CustomColors[1]);
    }
}
