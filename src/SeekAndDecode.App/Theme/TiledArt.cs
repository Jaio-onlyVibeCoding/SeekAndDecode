using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace SeekAndDecode.App.Theme;

/// <summary>
/// Fills its whole area with the tile of the sidebar artwork, device pixel for device pixel (spec/25). Whatever its size, nothing has to be rendered
/// again and no part of it is ever left empty.
/// </summary>
public sealed class TiledArt : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<TiledArt, Bitmap?>(nameof(Source));

    static TiledArt()
    {
        AffectsRender<TiledArt>(SourceProperty);
    }

    public TiledArt()
    {
        // At the exact size of its pixels: nothing to smooth, and smoothing would blur the edge of each tile
        RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Source is not { } tile)
        {
            return;
        }

        var size = tile.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        // The source of DrawImage is read in pixels of the bitmap, whatever its DPI; with its size in DIP only a part of it would be stretched over the tile
        var source = new Rect(0, 0, tile.PixelSize.Width, tile.PixelSize.Height);
        var (columns, rows) = ((int)Math.Ceiling(Bounds.Width / size.Width), (int)Math.Ceiling(Bounds.Height / size.Height));
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                context.DrawImage(tile, source, new Rect(column * size.Width, row * size.Height, size.Width, size.Height));
            }
        }
    }
}
