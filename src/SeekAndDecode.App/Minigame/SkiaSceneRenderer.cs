using System.Runtime.InteropServices;
using SeekAndDecode.Core.Minigame;
using SkiaSharp;

namespace SeekAndDecode.App.Minigame;

/// <summary>
/// Draws the minigame scenes with Skia at the real size of the panel (decision M6-10): boxes and texts in Segoe UI, the font every Windows
/// has. Skia comes with Avalonia: no new dependency. Runs in the game process, one scene at a time. A future game adds its own item kinds
/// here (spec/90, decision M6-12).
/// </summary>
public sealed class SkiaSceneRenderer : ISceneRenderer, IDisposable
{
    private SKTypeface? _regular;
    private SKTypeface? _bold;

    public void Render(MinigameScene scene, int width, int height, byte[] target)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(target);
        if (width < 1 || height < 1 || target.Length < width * height * 4)
        {
            throw new ArgumentException("The picture is too small for the size asked.", nameof(target));
        }

        var handle = GCHandle.Alloc(target, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, handle.AddrOfPinnedObject(), width * 4)
                ?? throw new InvalidOperationException("Skia could not create the picture.");
            var canvas = surface.Canvas;
            canvas.Clear(new SKColor(scene.Background));
            var viewport = SceneViewport.Fit(width, height);
            foreach (var item in scene.Items)
            {
                switch (item)
                {
                    case TextItem text:
                        DrawText(canvas, text, viewport);
                        break;
                    case RectItem rect:
                        canvas.Save();
                        canvas.Translate(viewport.OffsetX, viewport.OffsetY);
                        canvas.Scale(viewport.Scale);
                        DrawRect(canvas, rect);
                        canvas.Restore();
                        break;
                }
            }

            canvas.Flush();
        }
        finally
        {
            handle.Free();
        }
    }

    public void Dispose()
    {
        _regular?.Dispose();
        _bold?.Dispose();
        _regular = _bold = null;
    }

    private SKTypeface Typeface(bool bold) => bold
        ? _bold ??= SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default
        : _regular ??= SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;

    private static void DrawRect(SKCanvas canvas, RectItem rect)
    {
        var box = new SKRect(rect.X, rect.Y, rect.X + rect.W, rect.Y + rect.H);
        using (var fill = new SKPaint { Color = new SKColor(rect.Fill), IsAntialias = rect.Radius > 0 })
        {
            canvas.DrawRoundRect(box, rect.Radius, rect.Radius, fill);
        }

        if (rect.Border > 0)
        {
            using var stroke = new SKPaint { Color = new SKColor(rect.Stroke), Style = SKPaintStyle.Stroke, StrokeWidth = rect.Border, IsAntialias = rect.Radius > 0 };
            box.Inflate(-rect.Border / 2, -rect.Border / 2);
            canvas.DrawRoundRect(box, rect.Radius, rect.Radius, stroke);
        }
    }

    /// <summary>A text at whole device pixels, aligned and wrapped in its box.</summary>
    private void DrawText(SKCanvas canvas, TextItem text, SceneViewport viewport)
    {
        using var font = new SKFont(Typeface(text.Bold), text.Size * viewport.Scale) { Edging = SKFontEdging.Antialias, Subpixel = true };
        using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(text.Color) };
        var lines = text.Wrap && text.Width > 0 ? WrapLines(font, text.Text, text.Width * viewport.Scale) : [text.Text];
        var top = viewport.OffsetY + (text.Y * viewport.Scale) - font.Metrics.Ascent;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var left = viewport.OffsetX + (text.X * viewport.Scale);
            if (text.Width > 0)
            {
                var width = font.MeasureText(line);
                left += text.Align switch
                {
                    TextAlign.Center => ((text.Width * viewport.Scale) - width) / 2,
                    TextAlign.Right => (text.Width * viewport.Scale) - width,
                    _ => 0,
                };
            }

            canvas.DrawText(line, MathF.Round(left), MathF.Round(top + (i * font.Spacing)), font, paint);
        }
    }

    private static List<string> WrapLines(SKFont font, string text, float width)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureText(candidate) > width)
            {
                lines.Add(line);
                line = word;
            }
            else
            {
                line = candidate;
            }
        }

        if (line.Length > 0)
        {
            lines.Add(line);
        }

        return lines;
    }
}
