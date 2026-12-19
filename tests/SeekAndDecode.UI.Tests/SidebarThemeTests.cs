using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.Theme;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure.Logging;
using SkiaSharp;

namespace SeekAndDecode.UI.Tests;

/// <summary>spec/25: the sidebar artwork in the real window and the rendering service around it.</summary>
public class SidebarThemeTests
{
    [AvaloniaFact]
    public void Plate_brush_matches_the_readability_constants()
    {
        var brush = Assert.IsType<SolidColorBrush>(Avalonia.Application.Current!.FindResource("SadSidebarPlateBrush"), exactMatch: false);
        var plate = SidebarReadability.PlateColor;

        Assert.Equal(new Color((byte)Math.Round(SidebarReadability.PlateAlpha * 255), plate.R, plate.G, plate.B), brush.Color);
        Assert.True(SidebarReadability.WorstCaseLabelContrast() >= 4.5);
    }

    [AvaloniaFact]
    public void Window_shows_the_artwork_and_plates_after_the_first_render()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Settle();

        var service = host.SidebarTheme;
        Assert.True(service.HasArt);
        Assert.Equal(1, service.RenderCount);
        Assert.Contains("withArt", host.Window.FindControl<Border>("Sidebar")!.Classes);
        var expected = SidebarArtRenderer.PixelSize(host.Window.RenderScaling);
        Assert.Equal(new PixelSize(expected.Width, expected.Height), service.Art!.PixelSize);
        Assert.Contains(host.Log.Entries, e => e.Level == LogLevel.Info && e.Message.StartsWith("Sidebar artwork rendered", StringComparison.Ordinal));
        host.Window.Close();
    }

    public static TheoryData<ulong, string, double, bool> ContrastCases => new()
    {
        { 2024, "#B7410E", 1.0, false },
        { 7, "#FFFFFF", 1.0, false },
        { 99, "#FFFF00", 1.5, false },
        { 123456789, "#4C9EEB", 2.0, false },
        { 31337, "#00FF66", 1.0, false },
        { 7, "#FFFFFF", 1.0, true },
        { 99, "#FFFF00", 1.5, true },
        { 31337, "#00FF66", 2.0, true },
    };

    [AvaloniaTheory]
    [MemberData(nameof(ContrastCases))]
    public void Unselected_labels_and_icons_keep_AA_contrast_over_the_artwork(ulong seed, string hex, double scale, bool collapsed)
    {
        Assert.True(Rgb.TryParseHex(hex, out var color));
        var host = new TestHost(artSeed: seed, artColor: color, savedSettings: s => s with { Ui = s.Ui with { SidebarCollapsed = collapsed } });
        host.Window.Width = 1280;
        host.Window.Height = 1000;
        host.Window.Show();
        host.Window.SetRenderScaling(scale);
        Dispatcher.UIThread.RunJobs();

        // Hide the muted text and icons (unselected items and the toggle button): measure what is underneath them (plate over artwork)
        var sidebar = host.Window.FindControl<Border>("Sidebar")!;
        var owners = sidebar.GetVisualDescendants().OfType<Control>()
            .Where(c => (c is RadioButton r && r.Classes.Contains("nav") && r.IsChecked != true) || (c is Button b && b.Classes.Contains("sidebarToggle")))
            .ToList();
        var navItems = host.ViewModel.TopItems.Count + host.ViewModel.BottomItems.Count;
        Assert.Equal(navItems, owners.Count); // every unselected item (all but one) + the toggle button
        var marks = owners.SelectMany(o => o.GetVisualDescendants().OfType<Control>().Where(v => v is TextBlock or Avalonia.Controls.Shapes.Path))
            .Where(v => v.IsEffectivelyVisible)
            .ToList();
        Assert.Equal(collapsed ? navItems : (2 * (navItems - 1)) + 1, marks.Count); // icons, plus the labels when expanded
        foreach (var mark in marks)
        {
            mark.Opacity = 0;
        }

        host.Settle();
        Assert.True(host.SidebarTheme.HasArt);
        using var frame = host.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered");
        var pixels = Pixels(frame, out var stride);
        var bgra = frame.Format == PixelFormat.Bgra8888;

        var worst = double.MaxValue;
        var counted = 0;
        foreach (var mark in marks)
        {
            var origin = mark.TranslatePoint(default, host.Window) ?? throw new InvalidOperationException("Mark not in window");
            var x0 = (int)Math.Floor(origin.X * scale);
            var y0 = (int)Math.Floor(origin.Y * scale);
            var x1 = (int)Math.Ceiling((origin.X + mark.Bounds.Width) * scale);
            var y1 = (int)Math.Ceiling((origin.Y + mark.Bounds.Height) * scale);
            for (var y = y0; y < y1; y++)
            {
                for (var x = x0; x < x1; x++)
                {
                    var i = (y * stride) + (x * 4);
                    var under = bgra ? new Rgb(pixels[i + 2], pixels[i + 1], pixels[i]) : new Rgb(pixels[i], pixels[i + 1], pixels[i + 2]);
                    worst = Math.Min(worst, ColorMath.ContrastRatio(SidebarReadability.LabelColor, under));
                    counted++;
                }
            }
        }

        host.Window.Close();
        Assert.True(counted > 900, $"Only {counted} pixels measured");
        Assert.True(worst >= 4.5, $"Worst label contrast {worst:0.00}:1 (seed {seed}, colour {hex}, scale {scale}, collapsed {collapsed})");
    }

    [AvaloniaFact]
    public void Sidebar_collapses_to_an_icon_rail_and_back_without_rendering_again()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Settle();
        var sidebar = host.Window.FindControl<Border>("Sidebar")!;
        var titles = sidebar.GetVisualDescendants().OfType<RadioButton>().Select(r => r.GetVisualDescendants().OfType<TextBlock>().Single()).ToList();
        Assert.Equal(176, sidebar.Bounds.Width);
        Assert.All(titles, t => Assert.True(t.IsEffectivelyVisible));
        Assert.Equal("Collapse sidebar (Ctrl+B)", ToolTip.GetTip(host.Window.FindControl<Button>("SidebarToggle")!));
        var renders = host.SidebarTheme.RenderCount;

        host.Window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
        host.Settle();

        Assert.True(host.ViewModel.IsSidebarCollapsed);
        Assert.InRange(sidebar.Bounds.Width, 50, 64);
        Assert.All(titles, t => Assert.False(t.IsEffectivelyVisible));
        Assert.All(sidebar.GetVisualDescendants().OfType<RadioButton>(), r =>
        {
            Assert.True(ToolTip.GetServiceEnabled(r));
            Assert.Equal(r.GetValue(AutomationProperties.NameProperty), ToolTip.GetTip(r));
            Assert.True(r.Bounds.Width <= sidebar.Bounds.Width);
        });
        Assert.Equal("Expand sidebar (Ctrl+B)", ToolTip.GetTip(host.Window.FindControl<Button>("SidebarToggle")!));
        Assert.True(host.Settings.Current.Ui.SidebarCollapsed);
        Assert.Equal(renders, host.SidebarTheme.RenderCount);

        // Navigation still works on the rail (keyboard and commands)
        host.Window.KeyPressQwerty(PhysicalKey.Digit2, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.IsType<MapBuilderPageViewModel>(host.ViewModel.CurrentPage);

        host.Window.FindControl<Button>("SidebarToggle")!.Command!.Execute(null);
        host.Settle();
        Assert.False(host.ViewModel.IsSidebarCollapsed);
        Assert.Equal(176, sidebar.Bounds.Width);
        Assert.All(titles, t => Assert.True(t.IsEffectivelyVisible));
        Assert.False(host.Settings.Current.Ui.SidebarCollapsed);
        Assert.Equal(renders, host.SidebarTheme.RenderCount);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Collapsed_state_is_restored_at_startup()
    {
        var host = new TestHost(savedSettings: s => s with { Ui = s.Ui with { SidebarCollapsed = true } });
        host.Window.Show();
        host.Settle();

        Assert.True(host.ViewModel.IsSidebarCollapsed);
        Assert.False(host.ViewModel.IsSidebarExpanded);
        Assert.InRange(host.Window.FindControl<Border>("Sidebar")!.Bounds.Width, 50, 64);

        // The artwork is still laid out for the full sidebar width (spec/25: collapsing only crops it)
        Assert.Equal(175, host.Window.FindControl<Grid>("SidebarContent")!.Bounds.Width); // the rail only crops the full sidebar
        Assert.Equal(SidebarArtRenderer.PixelSize(1.0).Width, host.SidebarTheme.Art!.PixelSize.Width);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void A_rendering_failure_leaves_the_plain_sidebar_and_the_app_working()
    {
        var host = new TestHost(rasterizer: new ThrowingRasterizer());
        host.Window.Show();
        host.Settle();

        Assert.True(host.SidebarTheme.Failed);
        Assert.False(host.SidebarTheme.HasArt);
        Assert.DoesNotContain("withArt", host.Window.FindControl<Border>("Sidebar")!.Classes);
        Assert.Single(host.Log.Entries, e => e.Level == LogLevel.Warning && e.Exception is InvalidOperationException);

        // Later size changes do not retry, and the rest of the app keeps working
        host.Window.Height = 700;
        host.Settle();
        Assert.Single(host.Log.Entries, e => e.Level == LogLevel.Warning);
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        Assert.IsType<SettingsPageViewModel>(host.ViewModel.CurrentPage);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Repeated_scaling_changes_run_one_render_at_a_time_and_show_the_last_one()
    {
        var rasterizer = new SlowRasterizer(TimeSpan.FromMilliseconds(15));
        using var service = NewService(rasterizer);
        for (var i = 0; i < 25; i++)
        {
            service.UpdateScale(1.0 + (i * 0.04));
        }

        TestHost.Settle(service);

        Assert.Equal(1, service.MaxRendersInFlight);
        Assert.Equal(1, rasterizer.MaxConcurrent);
        Assert.True(service.HasArt);
        Assert.Equal(new PixelSize(196, 98), service.Art!.PixelSize);
        Assert.True(service.RenderCount < 25, $"{service.RenderCount} renders shown: older requests should be cancelled");
    }

    [AvaloniaFact]
    public void Only_scaling_or_colour_changes_render_and_old_bitmaps_are_released()
    {
        var rasterizer = new SlowRasterizer(TimeSpan.Zero);
        var colors = new FixedThemeColorSource(TestHost.ArtColor);
        var service = NewService(rasterizer, colors);

        service.UpdateScale(1.0);
        TestHost.Settle(service);
        service.UpdateScale(1.0);
        TestHost.Settle(service);
        Assert.Equal(1, rasterizer.Calls);
        Assert.Equal(0, service.ReleasedBitmaps);

        service.UpdateScale(1.5);
        TestHost.Settle(service);
        Assert.Equal(2, rasterizer.Calls);
        Assert.Equal(1, service.ReleasedBitmaps);

        colors.Set(new Rgb(0xFF, 0xFF, 0x00));
        TestHost.Settle(service);
        Assert.Equal(3, rasterizer.Calls);
        Assert.Equal(new Rgb(0xFF, 0xFF, 0x00), rasterizer.LastColor);
        Assert.Equal(2, service.ReleasedBitmaps);

        service.Dispose();
        Assert.False(service.HasArt);
        Assert.Equal(3, service.ReleasedBitmaps);
    }

    [AvaloniaFact]
    public void Bursts_of_scaling_and_colour_changes_are_debounced_into_one_render()
    {
        var rasterizer = new SlowRasterizer(TimeSpan.Zero);
        var colors = new FixedThemeColorSource(TestHost.ArtColor);
        using var service = new SidebarThemeService(rasterizer, colors, new MemoryLog(), new SidebarThemeOptions(TestHost.ArtSeed, TimeSpan.FromMilliseconds(300)));

        service.UpdateScale(1.0);
        TestHost.Settle(service);
        Assert.Equal(1, rasterizer.Calls);

        for (var i = 1; i <= 10; i++)
        {
            service.UpdateScale(1.0 + (i * 0.1));
        }

        colors.Set(new Rgb(0xFF, 0xFF, 0x00));
        Dispatcher.UIThread.RunJobs();
        TestHost.Settle(service);

        Assert.Equal(2, rasterizer.Calls);
        Assert.Equal(new Rgb(0xFF, 0xFF, 0x00), rasterizer.LastColor);
        Assert.Equal(new PixelSize(200, 100), service.Art!.PixelSize);
    }

    [AvaloniaFact]
    public void An_exception_from_a_cancelled_render_is_not_a_failure()
    {
        var rasterizer = new ThrowsWhenCancelledRasterizer();
        using var service = NewService(rasterizer);

        service.UpdateScale(1.0);
        Assert.True(rasterizer.FirstEntered.Wait(TimeSpan.FromSeconds(10)));
        service.UpdateScale(1.5);
        TestHost.Settle(service);

        Assert.False(service.Failed);
        Assert.True(service.HasArt);
        Assert.Equal(new PixelSize(150, 75), service.Art!.PixelSize);
    }

    [AvaloniaFact]
    public void Rail_tooltips_show_the_item_title()
    {
        var host = new TestHost(savedSettings: s => s with { Ui = s.Ui with { SidebarCollapsed = true } });
        host.Window.Show();
        host.Settle();

        var items = host.Window.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("nav")).ToList();
        Assert.All(items, r => Assert.Equal(Avalonia.Automation.AutomationProperties.GetName(r), ToolTip.GetTip(r)));

        // User report: the rail tooltip opened EMPTY. The text inside a tooltip is logically under the item, so a style that hides the item
        // titles on the rail must not hide it. Probe with the text block the tooltip shows for a string tip.
        var item = items.Single(r => Avalonia.Automation.AutomationProperties.GetName(r) == "Files and Conversion");
        var shown = new TextBlock { Text = (string)ToolTip.GetTip(item)! };
        ToolTip.SetTip(item, shown);
        ToolTip.SetIsOpen(item, true);
        Dispatcher.UIThread.RunJobs();

        Assert.True(ToolTip.GetIsOpen(item));
        Assert.True(shown.IsVisible, "The tooltip text is hidden by a sidebar style");
        Assert.Equal("Files and Conversion", shown.Text);
        ToolTip.SetIsOpen(item, false);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Keyboard_focus_moves_through_the_collapsed_rail()
    {
        var host = new TestHost(savedSettings: s => s with { Ui = s.Ui with { SidebarCollapsed = true } });
        host.Window.Show();
        host.Settle();

        var toggle = host.Window.FindControl<Button>("SidebarToggle")!;
        Assert.True(toggle.Focus(NavigationMethod.Tab));
        host.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        var focused = Assert.IsType<RadioButton>(host.Window.FocusManager!.GetFocusedElement());
        Assert.Contains("nav", focused.Classes);
        Assert.Equal("Files and Conversion", Avalonia.Automation.AutomationProperties.GetName(focused));

        host.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(host.ViewModel.IsSidebarCollapsed);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Invalid_scalings_are_ignored()
    {
        var rasterizer = new SlowRasterizer(TimeSpan.Zero);
        using var service = NewService(rasterizer);

        service.UpdateScale(0);
        service.UpdateScale(-1);
        service.UpdateScale(double.NaN);
        service.UpdateScale(double.PositiveInfinity);
        TestHost.Settle(service);

        Assert.Equal(0, rasterizer.Calls);
        Assert.False(service.HasArt);
    }

    [AvaloniaFact]
    public void Making_the_window_larger_renders_nothing_and_leaves_no_part_of_the_sidebar_plain()
    {
        var host = new TestHost();
        host.Window.Width = 1280;
        host.Window.Height = 720;
        host.Window.Show();
        host.Settle();
        var renders = host.SidebarTheme.RenderCount;

        // Before the tile the picture ended at the old height, and the plain colour showed below it until a new one was ready
        host.Window.Height = 1400;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(renders, host.SidebarTheme.RenderCount);

        using var frame = host.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered");
        var pixels = Pixels(frame, out var stride);
        var bgra = frame.Format == PixelFormat.Bgra8888;
        var plain = new Rgb(0x16, 0x17, 0x1A);
        var sidebar = host.Window.FindControl<Border>("Sidebar")!;
        var origin = sidebar.TranslatePoint(default, host.Window)!.Value;
        Assert.True(sidebar.Bounds.Height > 1200);
        for (var y = (int)origin.Y; y < (int)(origin.Y + sidebar.Bounds.Height); y++)
        {
            var i = (y * stride) + (4 * 4);
            var pixel = bgra ? new Rgb(pixels[i + 2], pixels[i + 1], pixels[i]) : new Rgb(pixels[i], pixels[i + 1], pixels[i + 2]);
            Assert.NotEqual(plain, pixel);
        }

        host.Window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.0)]
    public void The_sidebar_shows_the_tile_pixel_for_pixel_at_every_scaling(double scale)
    {
        var host = new TestHost();
        host.Window.Width = 1280;
        host.Window.Height = 1200;
        host.Window.Show();
        host.Window.SetRenderScaling(scale);
        Dispatcher.UIThread.RunJobs();
        host.Window.FindControl<Control>("SidebarNav")!.IsVisible = false;
        host.Settle();

        using var tile = new SkiaSidebarArtRasterizer().Render(TestHost.ArtSeed, scale, TestHost.ArtColor, CancellationToken.None);
        using var frame = host.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered");
        var pixels = Pixels(frame, out var stride);
        var bgra = frame.Format == PixelFormat.Bgra8888;
        var art = host.Window.FindControl<Control>("SidebarArt")!;
        var origin = art.TranslatePoint(default, host.Window)!.Value;
        var (x0, y0) = ((int)Math.Round(origin.X * scale), (int)Math.Round(origin.Y * scale));
        var (width, height) = ((int)(art.Bounds.Width * scale) - 2, (int)(art.Bounds.Height * scale) - 2);
        Assert.True(height > tile.Height * 2, "the sidebar must show the tile more than once");

        var different = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = ((y0 + y) * stride) + ((x0 + x) * 4);
                var shown = bgra ? new Rgb(pixels[i + 2], pixels[i + 1], pixels[i]) : new Rgb(pixels[i], pixels[i + 1], pixels[i + 2]);
                var expected = tile.GetPixel(x % tile.Width, y % tile.Height);
                if (shown != new Rgb(expected.Red, expected.Green, expected.Blue))
                {
                    different++;
                }
            }
        }

        host.Window.Close();
        Assert.True(different == 0, $"{different} of {width * height} pixels are not those of the tile at scaling {scale}");
    }

    [Theory]
    [InlineData(1UL, 1.0)]
    [InlineData(2024UL, 1.25)]
    [InlineData(77_777UL, 1.5)]
    [InlineData(31_415_926UL, 1.75)]
    [InlineData(5UL, 2.0)]
    [InlineData(5UL, 3.0)]
    public void The_tile_is_a_whole_number_of_pixels_and_repeats_with_no_seam(ulong seed, double scale)
    {
        using var tile = new SkiaSidebarArtRasterizer().Render(seed, scale, TestHost.ArtColor, CancellationToken.None);

        Assert.Equal(SidebarArtRenderer.PixelSize(scale), new SKSizeI(tile.Width, tile.Height));

        // The picture also repeats at half of the tile in both directions: if the edges did not meet exactly, the two halves would differ
        var (halfX, halfY) = (tile.Width / 2, tile.Height / 2);
        Assert.Equal(tile.Width, halfX * 2);
        Assert.Equal(tile.Height, halfY * 2);
        for (var y = 0; y < tile.Height; y++)
        {
            for (var x = 0; x < tile.Width; x++)
            {
                Assert.Equal(tile.GetPixel(x, y), tile.GetPixel((x + halfX) % tile.Width, (y + halfY) % tile.Height));
            }
        }
    }

    [Theory]
    [InlineData(1.0, 4)]
    [InlineData(1.25, 5)]
    [InlineData(1.5, 6)]
    [InlineData(2.0, 8)]
    public void The_tile_is_8_bit_square_pixels_of_4_DIP_in_the_three_inks_of_the_theme(double scale, int devicePixels)
    {
        // User 2026-11-17, proposal A: the same world in 8-bit
        using var tile = new SkiaSidebarArtRasterizer().Render(TestHost.ArtSeed, scale, TestHost.ArtColor, CancellationToken.None);
        Assert.Equal(devicePixels, SidebarArtRenderer.DevicePixelsPerArtPixel(scale));
        Assert.Equal(new SKSizeI(52 * devicePixels, 90 * devicePixels), new SKSizeI(tile.Width, tile.Height));

        var tones = ThemeTones.Derive(TestHost.ArtColor);
        SKColor[] inks = [new(tones.InkDim.R, tones.InkDim.G, tones.InkDim.B), new(tones.Ink.R, tones.Ink.G, tones.Ink.B), new(tones.Highlight.R, tones.Highlight.G, tones.Highlight.B)];
        var used = new HashSet<SKColor>();
        for (var y = 0; y < tile.Height; y++)
        {
            for (var x = 0; x < tile.Width; x++)
            {
                var pixel = tile.GetPixel(x, y);
                Assert.Contains(pixel, inks);
                used.Add(pixel);

                // every device pixel has the colour of the first pixel of its art pixel
                Assert.Equal(tile.GetPixel(x - (x % devicePixels), y - (y % devicePixels)), pixel);
            }
        }

        Assert.Equal(3, used.Count);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void Nothing_in_the_tile_is_as_dark_as_black(double scale)
    {
        using var tile = new SkiaSidebarArtRasterizer().Render(TestHost.ArtSeed, scale, TestHost.ArtColor, CancellationToken.None);
        var limit = ColorMath.RelativeLuminance(ThemeTones.Derive(TestHost.ArtColor).Base) * 1.5;
        var dark = 0;
        for (var y = 0; y < tile.Height; y++)
        {
            for (var x = 0; x < tile.Width; x++)
            {
                var p = tile.GetPixel(x, y);
                if (ColorMath.RelativeLuminance(new Rgb(p.Red, p.Green, p.Blue)) <= limit)
                {
                    dark++;
                }
            }
        }

        Assert.True(dark == 0, $"{dark} pixels as dark as the void of the old artwork");
    }

    private static SidebarThemeService NewService(ISidebarArtRasterizer rasterizer, IThemeColorSource? colors = null) =>
        new(rasterizer, colors ?? new FixedThemeColorSource(TestHost.ArtColor), new MemoryLog(), new SidebarThemeOptions(TestHost.ArtSeed, TimeSpan.Zero));

    private static byte[] Pixels(Bitmap frame, out int stride)
    {
        Assert.True(frame.Format == PixelFormat.Bgra8888 || frame.Format == PixelFormat.Rgba8888, $"Unexpected frame format {frame.Format}");
        var size = frame.PixelSize;
        stride = size.Width * 4;
        var bytes = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            frame.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), bytes.Length, stride);
            return bytes;
        }
        finally
        {
            handle.Free();
        }
    }

    private sealed class ThrowingRasterizer : ISidebarArtRasterizer
    {
        public SKBitmap Render(ulong seed, double scale, Rgb color, CancellationToken cancellation) =>
            throw new InvalidOperationException("Rendering failed on purpose");
    }

    /// <summary>The first render blocks until cancelled and then throws a non-cancellation exception (like a disposed handle would).</summary>
    private sealed class ThrowsWhenCancelledRasterizer : ISidebarArtRasterizer
    {
        private int _calls;

        public ManualResetEventSlim FirstEntered { get; } = new();

        public SKBitmap Render(ulong seed, double scale, Rgb color, CancellationToken cancellation)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                FirstEntered.Set();
                SpinWait.SpinUntil(() => cancellation.IsCancellationRequested, TimeSpan.FromSeconds(10));
                throw new ObjectDisposedException("handle", "Used after cancellation on purpose");
            }

            return new SKBitmap((int)Math.Ceiling(100 * scale), (int)Math.Ceiling(50 * scale), SKColorType.Bgra8888, SKAlphaType.Premul);
        }
    }

    /// <summary>Plain bitmap of the requested device size after a delay; records calls and concurrency.</summary>
    private sealed class SlowRasterizer(TimeSpan delay) : ISidebarArtRasterizer
    {
        private int _running;
        private int _maxConcurrent;
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);

        public Rgb LastColor { get; private set; }

        public SKBitmap Render(ulong seed, double scale, Rgb color, CancellationToken cancellation)
        {
            Interlocked.Increment(ref _calls);
            var running = Interlocked.Increment(ref _running);
            lock (this)
            {
                _maxConcurrent = Math.Max(_maxConcurrent, running);
                LastColor = color;
            }

            try
            {
                cancellation.WaitHandle.WaitOne(delay);
                cancellation.ThrowIfCancellationRequested();
                var bitmap = new SKBitmap((int)Math.Ceiling(100 * scale), (int)Math.Ceiling(50 * scale), SKColorType.Bgra8888, SKAlphaType.Premul);
                bitmap.Erase(new SKColor(color.R, color.G, color.B));
                return bitmap;
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }
    }
}
