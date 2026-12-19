using Avalonia;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace SeekAndDecode.App.Views;

/// <summary>
/// An icon: a <see cref="ShapePath"/> (same styles, <c>Path.icon</c>) whose drawing is centred in its box. A plain Path with Stretch="Uniform" and a
/// fixed Width and Height scales the drawing but leaves it at the top left, so a wide icon sat higher than the text next to it (user 2026-11-14).
/// It owns its RenderTransform (a translation): an icon that must rotate stays a plain Path.
/// </summary>
public sealed class IconPath : ShapePath
{
    private readonly TranslateTransform _centre = new();

    public IconPath() => RenderTransform = _centre;

    protected override Type StyleKeyOverride => typeof(ShapePath);

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        if (RenderedGeometry?.Bounds is { } drawn && (drawn.Width > 0 || drawn.Height > 0))
        {
            _centre.X = ((size.Width - drawn.Width) / 2) - drawn.X;
            _centre.Y = ((size.Height - drawn.Height) / 2) - drawn.Y;
        }

        return size;
    }
}
