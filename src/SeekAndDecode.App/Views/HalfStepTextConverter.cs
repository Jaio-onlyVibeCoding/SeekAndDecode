using System.Globalization;
using Avalonia.Data.Converters;

namespace SeekAndDecode.App.Views;

/// <summary>
/// For a number box in steps of 0.5: always shows a dot, like the rest of the app, whatever the Windows language, and takes a
/// comma as well, as "12,5" would otherwise read as 125. What is typed goes to the nearest step here, so the box shows the value
/// in force. Text that is no number gives null, and the box goes back to its value.
/// </summary>
public sealed class HalfStepTextConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Switch(value);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Switch(value);

    /// <summary>Text becomes a number and a number becomes text, whichever way the box asks.</summary>
    private static object? Switch(object? value) => value switch
    {
        decimal number => number.ToString("0.0", CultureInfo.InvariantCulture),
        string text => decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Round(parsed * 2, MidpointRounding.AwayFromZero) / 2
            : null,
        _ => null,
    };
}
