using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.App.ViewModels;

/// <summary>One of R, G, B: a slider and a number box on the same value (spec/40).</summary>
public sealed partial class RgbChannel : ObservableObject
{
    private readonly Action _changed;

    internal RgbChannel(string label, Action changed)
    {
        Label = label;
        _changed = changed;
    }

    public string Label { get; }

    /// <summary>Slider value, 0-255.</summary>
    [ObservableProperty]
    public partial double Value { get; set; }

    /// <summary>Number box value; an empty box changes nothing.</summary>
    public decimal? BoxValue
    {
        get => (decimal)Math.Round(Value);
        set
        {
            if (value is { } number)
            {
                Value = (double)Math.Clamp(Math.Round(number), 0, 255);
            }

            OnPropertyChanged();
        }
    }

    public byte Byte => (byte)Math.Clamp(Math.Round(Value), 0, 255);

    partial void OnValueChanged(double value)
    {
        OnPropertyChanged(nameof(BoxValue));
        _changed();
    }
}

/// <summary>
/// The RGB colour picker of the highlight rules and the alert colour (spec/40, spec/45): R/G/B numbers and sliders, a hex field and a live
/// preview, with a warning when the colour is hard to read on the dark list.
/// </summary>
public sealed partial class RgbPickerViewModel : ObservableObject
{
    private readonly Action<string> _colorChanged;
    private bool _syncing;

    public RgbPickerViewModel(string color, Action<string> colorChanged)
    {
        _colorChanged = colorChanged ?? throw new ArgumentNullException(nameof(colorChanged));
        Channels = [new RgbChannel("R", OnChannelChanged), new RgbChannel("G", OnChannelChanged), new RgbChannel("B", OnChannelChanged)];
        Set(color);
    }

    public IReadOnlyList<RgbChannel> Channels { get; }

    /// <summary>Accepts #RRGGBB, with or without the #.</summary>
    [ObservableProperty]
    public partial string Hex { get; set; } = "";

    [ObservableProperty]
    public partial IBrush Preview { get; private set; } = Brushes.Transparent;

    [ObservableProperty]
    public partial string HexError { get; private set; } = "";

    /// <summary>Empty when the colour reads well on the dark list.</summary>
    [ObservableProperty]
    public partial string ContrastWarning { get; private set; } = "";

    public string Color => new Rgb(Channels[0].Byte, Channels[1].Byte, Channels[2].Byte).ToHex();

    /// <summary>Shows a colour without reporting a change.</summary>
    public void Set(string color)
    {
        if (!Rgb.TryParseHex(color, out var rgb))
        {
            return;
        }

        _syncing = true;
        Channels[0].Value = rgb.R;
        Channels[1].Value = rgb.G;
        Channels[2].Value = rgb.B;
        Hex = rgb.ToHex();
        HexError = "";
        _syncing = false;
        ShowColor(rgb);
    }

    partial void OnHexChanged(string value)
    {
        if (_syncing)
        {
            return;
        }

        if (!Rgb.TryParseHex(value, out var rgb))
        {
            HexError = "Use six hex digits, e.g. #FFB020.";
            return;
        }

        HexError = "";
        _syncing = true;
        Channels[0].Value = rgb.R;
        Channels[1].Value = rgb.G;
        Channels[2].Value = rgb.B;
        _syncing = false;
        ShowColor(rgb);
        _colorChanged(rgb.ToHex());
    }

    private void OnChannelChanged()
    {
        if (_syncing)
        {
            return;
        }

        var rgb = new Rgb(Channels[0].Byte, Channels[1].Byte, Channels[2].Byte);
        _syncing = true;
        Hex = rgb.ToHex();
        HexError = "";
        _syncing = false;
        ShowColor(rgb);
        _colorChanged(rgb.ToHex());
    }

    private void ShowColor(Rgb rgb)
    {
        Preview = new SolidColorBrush(Avalonia.Media.Color.FromRgb(rgb.R, rgb.G, rgb.B));
        ContrastWarning = ReadableColors.IsPoorOnDarkList(rgb)
            ? "This colour is hard to read on the dark list: choose a lighter one."
            : "";
    }
}
