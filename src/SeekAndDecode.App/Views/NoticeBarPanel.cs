using Avalonia;
using Avalonia.Controls;

namespace SeekAndDecode.App.Views;

/// <summary>
/// Lays out the message bar drawn over the conversion bar (spec/20 "Messages"): every line of the text (first child) has the same full width;
/// the controls (second child: seconds left and Close) stay at the right of the bottom row. The last line of text shares the bottom row when it
/// fits; otherwise the bottom row is added under the text.
/// </summary>
public sealed class NoticeBarPanel : Panel
{
    public static readonly StyledProperty<double> RowHeightProperty = AvaloniaProperty.Register<NoticeBarPanel, double>(nameof(RowHeight), 31);


    private const double Gap = 12;

    /// <summary>Height of the bottom row: the same as the conversion bar.</summary>
    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }


    private (double Height, double TextTop) Compute(double textWidth, TextBlock text, Control controls)
    {
        var lines = text.TextLayout.TextLines;
        var lineHeight = lines.Count > 0 ? lines[0].Height : 0;
        var lastLine = lines.Count > 0 ? lines[lines.Count - 1].WidthIncludingTrailingWhitespace : 0;
        var top = Math.Max(0, (RowHeight - lineHeight) / 2);
        var sharesRow = lastLine + Gap + controls.DesiredSize.Width <= textWidth;
        var linesAbove = sharesRow ? Math.Max(0, lines.Count - 1) : lines.Count;
        var height = sharesRow ? (linesAbove * lineHeight) + RowHeight : top + (linesAbove * lineHeight) + RowHeight;
        return (height, top);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count < 2 || Children[0] is not TextBlock text)
        {
            return default;
        }

        var controls = Children[1];
        controls.Measure(Size.Infinity);
        text.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return new Size(availableSize.Width, Compute(availableSize.Width, text, controls).Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count < 2 || Children[0] is not TextBlock text)
        {
            return finalSize;
        }

        var controls = Children[1];
        var (height, top) = Compute(finalSize.Width, text, controls);
        text.Arrange(new Rect(0, top, finalSize.Width, text.DesiredSize.Height));
        var size = controls.DesiredSize;
        controls.Arrange(new Rect(finalSize.Width - size.Width, height - RowHeight + ((RowHeight - size.Height) / 2), size.Width, size.Height));
        return finalSize;
    }
}
