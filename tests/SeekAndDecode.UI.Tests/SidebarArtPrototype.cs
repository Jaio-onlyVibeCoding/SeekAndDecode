using System.Diagnostics;
using System.Globalization;
using System.Text;
using SeekAndDecode.App.Theme;
using SeekAndDecode.Core.Theme;
using SkiaSharp;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// Prototype (opt-in, run with SAD_THEME_PROTOTYPE=1): renders the sidebar tile for several seeds and colours at 100% and 200%, repeated over a
/// sidebar with a mock of its items (plates + labels), to artifacts/theme-prototype/, plus a timing report.
/// SAD_THEME_ACCENT=#RRGGBB sets the "Windows accent" colour.
/// </summary>
public class SidebarArtPrototype
{
    private const double SidebarWidth = 176;
    private const double SidebarHeight = 1016;
    private static readonly ulong[] Seeds = [11, 2024, 77_777, 31_415_926];

    [Fact]
    public void Render_prototype_sheets()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("SAD_THEME_PROTOTYPE") == "1", "Prototype rendering is opt-in (SAD_THEME_PROTOTYPE=1)");

        var accent = Rgb.TryParseHex(Environment.GetEnvironmentVariable("SAD_THEME_ACCENT"), out var a) ? a : new Rgb(0x00, 0x78, 0xD4);
        var colours = new (string Name, Rgb Color)[] { ("accent", accent), ("rust", new Rgb(0xB7, 0x41, 0x0E)), ("yellow", new Rgb(0xF2, 0xD2, 0x1B)), ("steel", new Rgb(0x46, 0x82, 0xB4)) };
        var folder = Path.Combine(RepoRoot(), "artifacts", "theme-prototype");
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var rasterizer = new SkiaSidebarArtRasterizer();

        foreach (var scale in new[] { 1.0, 2.0 })
        {
            foreach (var (name, color) in colours)
            {
                foreach (var seed in Seeds)
                {
                    var watch = Stopwatch.StartNew();
                    using var tile = rasterizer.Render(seed, scale, color, CancellationToken.None);
                    watch.Stop();
                    using var sidebar = Repeat(tile, (int)(SidebarWidth * scale), (int)(SidebarHeight * scale));
                    var minContrast = DrawMockItems(sidebar, scale);
                    report.AppendLine(CultureInfo.InvariantCulture,
                        $"{name,-7} {color} seed {seed,9} @{scale * 100:0}% tile {tile.Width}x{tile.Height}: render {watch.ElapsedMilliseconds,4} ms, min label contrast {minContrast:0.00}");
                    Save(sidebar, Path.Combine(folder, $"{name}_seed{seed}_{scale * 100:0}.png"));
                }
            }
        }

        File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
    }

    private static SKBitmap Repeat(SKBitmap tile, int width, int height)
    {
        var result = new SKBitmap(width, height);
        using var canvas = new SKCanvas(result);
        for (var y = 0; y < height; y += tile.Height)
        {
            for (var x = 0; x < width; x += tile.Width)
            {
                canvas.DrawBitmap(tile, x, y);
            }
        }

        canvas.Flush();
        return result;
    }

    /// <summary>Draws the sidebar items like the app (plates, selected item, labels) and returns the worst label contrast measured.</summary>
    private static double DrawMockItems(SKBitmap bitmap, double scale)
    {
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)scale);
        using var typeface = SKTypeface.FromFamilyName("Segoe UI");
        using var font = new SKFont(typeface, 14);
        var label = new SKColor(0xAE, 0xB2, 0xB8);
        var items = new (string Title, float Top, bool Selected)[]
        {
            ("Files and Conversion", 12, true), ("Pixelmap Builder", 53, false),
            ("Settings", (float)SidebarHeight - 92, false), ("Diagnostics", (float)SidebarHeight - 51, false),
        };

        var worst = double.MaxValue;
        foreach (var (title, top, selected) in items)
        {
            var rect = new SKRect(8, top, (float)SidebarWidth - 8, top + 37);
            using var plate = new SKPaint { Color = new SKColor(SidebarReadability.PlateColor.R, SidebarReadability.PlateColor.G, SidebarReadability.PlateColor.B, (byte)(SidebarReadability.PlateAlpha * 255)), IsAntialias = true };
            canvas.DrawRoundRect(rect, 6, 6, plate);
            canvas.Flush();
            if (selected)
            {
                using var sel = new SKPaint { Color = new SKColor(0x2C, 0x3E, 0x55), IsAntialias = true };
                canvas.DrawRoundRect(rect, 6, 6, sel);
            }
            else
            {
                worst = Math.Min(worst, MinContrast(bitmap, rect, scale, label));
            }

            using var text = new SKPaint { Color = selected ? new SKColor(0xEC, 0xED, 0xEF) : label, IsAntialias = true };
            canvas.DrawText(title, rect.Left + 40, rect.MidY + 5, SKTextAlign.Left, font, text);
        }

        canvas.Flush();
        return worst;
    }

    /// <summary>Worst contrast between the label colour and the plate area pixels (before the label is drawn).</summary>
    private static double MinContrast(SKBitmap bitmap, SKRect rect, double scale, SKColor label)
    {
        var labelRgb = new Rgb(label.Red, label.Green, label.Blue);
        var worst = double.MaxValue;
        for (var y = (int)((rect.Top + 4) * scale); y < (int)((rect.Bottom - 4) * scale); y++)
        {
            for (var x = (int)((rect.Left + 8) * scale); x < (int)((rect.Right - 8) * scale); x++)
            {
                var p = bitmap.GetPixel(x, y);
                worst = Math.Min(worst, ColorMath.ContrastRatio(labelRgb, new Rgb(p.Red, p.Green, p.Blue)));
            }
        }

        return worst;
    }

    private static void Save(SKBitmap bitmap, string path)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SeekAndDecode.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found");
    }
}
