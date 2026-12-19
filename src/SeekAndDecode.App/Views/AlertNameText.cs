using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using SeekAndDecode.Core.FileNames;

namespace SeekAndDecode.App.Views;

/// <summary>
/// A file name with the characters that triggered a filename alert drawn in the alert colour (spec/45).
/// Flagged whitespace also gets a translucent background so an otherwise invisible space can be seen.
/// </summary>
public sealed class AlertNameText : TextBlock
{
    public static readonly StyledProperty<IReadOnlyList<NameRun>?> RunsProperty =
        AvaloniaProperty.Register<AlertNameText, IReadOnlyList<NameRun>?>(nameof(Runs));

    public static readonly StyledProperty<IBrush?> AlertForegroundProperty =
        AvaloniaProperty.Register<AlertNameText, IBrush?>(nameof(AlertForeground));

    static AlertNameText()
    {
        RunsProperty.Changed.AddClassHandler<AlertNameText>((t, _) => t.Rebuild());
        AlertForegroundProperty.Changed.AddClassHandler<AlertNameText>((t, _) => t.Rebuild());
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public IReadOnlyList<NameRun>? Runs
    {
        get => GetValue(RunsProperty);
        set => SetValue(RunsProperty, value);
    }

    public IBrush? AlertForeground
    {
        get => GetValue(AlertForegroundProperty);
        set => SetValue(AlertForegroundProperty, value);
    }

    private void Rebuild()
    {
        var runs = Runs ?? [];
        Inlines ??= [];
        Inlines.Clear();
        var alert = AlertForeground ?? Brushes.Orange;
        var spaceMarker = alert is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, 0.35) : null;
        foreach (var part in runs)
        {
            var run = new Run(part.Text);
            if (part.IsFlagged)
            {
                run.Foreground = alert;
                run.FontWeight = FontWeight.SemiBold;
                if (part.Text.All(char.IsWhiteSpace))
                {
                    run.Background = spaceMarker;
                }
            }

            Inlines.Add(run);
        }
    }
}
