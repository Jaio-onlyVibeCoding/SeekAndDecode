using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Pixelmap;

namespace SeekAndDecode.App.ViewModels;

/// <summary>A background choice as in pixl Grid: the background and its brightness in one entry ("25% Colour").</summary>
public readonly record struct BackgroundOption(DisplayBackground Background, int Brightness);

/// <summary>Which of the two logos of a display.</summary>
public enum LogoKind
{
    Corner,
    Center,
}

/// <summary>
/// One display of the Display Builder (spec/55, decision M5b-4): a row of the displays table. Every change tells the owner, which rebuilds the displays.
/// </summary>
public sealed partial class DisplayRowViewModel : ObservableObject
{
    private static readonly HashSet<string> NotLayout =
    [
        nameof(IsSelected), nameof(Number), nameof(UsesSolid), nameof(HasProblem), nameof(SolidColorText), nameof(SolidBrush), nameof(DisplayLabel),
        nameof(CornerLogoTip), nameof(CenterLogoTip), nameof(CornerLogoOn), nameof(CenterLogoOn), nameof(CornerLogoPath), nameof(CenterLogoPath),
    ];

    private readonly DisplayBuilderViewModel _owner;
    private bool _loading;

    public DisplayRowViewModel(DisplayBuilderViewModel owner, LedDisplayLayout layout)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Load(layout);
    }

    public static IReadOnlyList<Choice<BackgroundOption>> BackgroundChoices { get; } =
    [
        new(new(DisplayBackground.ColourTiles, 100), "Colour"), new(new(DisplayBackground.ColourTiles, 50), "50% Colour"),
        new(new(DisplayBackground.ColourTiles, 25), "25% Colour"),
        new(new(DisplayBackground.Rainbow, 100), "Rainbow"), new(new(DisplayBackground.Rainbow, 50), "50% Rainbow"), new(new(DisplayBackground.Rainbow, 25), "25% Rainbow"),
        new(new(DisplayBackground.RgbTiles, 100), "RGB"), new(new(DisplayBackground.CmyTiles, 100), "CMY"), new(new(DisplayBackground.Checker, 100), "Checker"),
        new(new(DisplayBackground.HueSweepHorizontal, 100), "Hue sweep H"), new(new(DisplayBackground.HueSweepVertical, 100), "Hue sweep V"),
        new(new(DisplayBackground.GreyRampHorizontal, 100), "Grey ramp H"), new(new(DisplayBackground.GreyRampVertical, 100), "Grey ramp V"),
        new(new(DisplayBackground.Solid, 100), "Solid colour"), new(new(DisplayBackground.Black, 100), "Black"),
    ];

    public DisplayBuilderViewModel Owner => _owner;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayLabel))]
    public partial int Number { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>The display has an error: its number is shown in the error colour.</summary>
    [ObservableProperty]
    public partial bool HasProblem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayLabel))]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial decimal? TileWidth { get; set; }

    [ObservableProperty]
    public partial decimal? TileHeight { get; set; }

    [ObservableProperty]
    public partial decimal? Columns { get; set; }

    [ObservableProperty]
    public partial decimal? Rows { get; set; }

    /// <summary>Scale of the corner logo in % (where the offsets were).</summary>
    [ObservableProperty]
    public partial decimal? CornerScale { get; set; }

    [ObservableProperty]
    public partial decimal? CenterScale { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesSolid))]
    public partial Choice<BackgroundOption> BackgroundChoice { get; set; } = BackgroundChoices[2];

    public bool UsesSolid => BackgroundChoice.Value.Background == DisplayBackground.Solid;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SolidColorText), nameof(SolidBrush))]
    public partial string SolidColor { get; set; } = "#1E5AA8";

    public Avalonia.Media.IBrush SolidBrush => DisplayBuilderViewModel.Swatch(SolidColor);

    public string SolidColorText => "Solid colour " + SolidColor + ". Click to change it.";

    [ObservableProperty]
    public partial bool Borders { get; set; }

    [ObservableProperty]
    public partial bool Numbers { get; set; }

    [ObservableProperty]
    public partial bool ShowName { get; set; }

    [ObservableProperty]
    public partial bool Circle { get; set; }

    [ObservableProperty]
    public partial bool Diagonals { get; set; }

    [ObservableProperty]
    public partial bool Info { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CornerLogoTip))]
    public partial bool CornerLogoOn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CornerLogoTip))]
    public partial string? CornerLogoPath { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CenterLogoTip))]
    public partial bool CenterLogoOn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CenterLogoTip))]
    public partial string? CenterLogoPath { get; set; }

    public string CornerLogoTip => LogoTip("Corner logo (top-left and bottom-right)", CornerLogoOn, CornerLogoPath);

    public string CenterLogoTip => LogoTip("Centre logo (under the name)", CenterLogoOn, CenterLogoPath);

    [ObservableProperty]
    public partial decimal? TileWidthMm { get; set; }

    [ObservableProperty]
    public partial decimal? TileHeightMm { get; set; }

    public string DisplayLabel => string.IsNullOrWhiteSpace(Name) ? $"Display {Number}" : Name.Trim();

    private static string LogoTip(string what, bool on, string? path) =>
        on && path is not null ? $"{what}: {path}" : $"{what}. Tick it to choose an image file.";

    /// <summary>The layout the row describes now.</summary>
    public LedDisplayLayout ToLayout() => new()
    {
        Name = Name ?? "",
        TileWidth = ToInt(TileWidth),
        TileHeight = ToInt(TileHeight),
        TileWidthMm = ToDouble(TileWidthMm),
        TileHeightMm = ToDouble(TileHeightMm),
        Columns = ToInt(Columns),
        Rows = ToInt(Rows),
        Background = BackgroundChoice.Value.Background,
        Brightness = BackgroundChoice.Value.Brightness,
        SolidColor = SolidColor,
        Overlays = new DisplayOverlays { Borders = Borders, Numbers = Numbers, Name = ShowName, Circle = Circle, Diagonals = Diagonals, Info = Info },
        CornerLogo = new DisplayLogo { On = CornerLogoOn, Path = CornerLogoPath, Scale = ScaleOf(CornerScale) },
        CenterLogo = new DisplayLogo { On = CenterLogoOn, Path = CenterLogoPath, Scale = ScaleOf(CenterScale) },
    };

    public void Load(LedDisplayLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _loading = true;
        try
        {
            Name = layout.Name;
            TileWidth = layout.TileWidth;
            TileHeight = layout.TileHeight;
            TileWidthMm = ToDecimal(layout.TileWidthMm);
            TileHeightMm = ToDecimal(layout.TileHeightMm);
            Columns = layout.Columns;
            Rows = layout.Rows;
            BackgroundChoice = BackgroundChoices.FirstOrDefault(c => c.Value == new BackgroundOption(layout.Background, layout.Brightness))
                ?? BackgroundChoices.FirstOrDefault(c => c.Value.Background == layout.Background) ?? BackgroundChoices[0];
            SolidColor = layout.SolidColor;
            var o = layout.Overlays;
            Borders = o.Borders;
            Numbers = o.Numbers;
            ShowName = o.Name;
            Circle = o.Circle;
            Diagonals = o.Diagonals;
            Info = o.Info;
            CornerLogoOn = layout.CornerLogo.On;
            CornerLogoPath = layout.CornerLogo.Path;
            CornerScale = layout.CornerLogo.Scale;
            CenterLogoOn = layout.CenterLogo.On;
            CenterLogoPath = layout.CenterLogo.Path;
            CenterScale = layout.CenterLogo.Scale;
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Sets a logo without asking for a file (after the dialog, or when its file turned out missing).</summary>
    public void SetLogo(LogoKind kind, bool on, string? path)
    {
        _loading = true;
        try
        {
            if (kind == LogoKind.Corner)
            {
                CornerLogoPath = path;
                CornerLogoOn = on;
            }
            else
            {
                CenterLogoPath = path;
                CenterLogoOn = on;
            }
        }
        finally
        {
            _loading = false;
        }

        _owner.RowChanged(this);
    }

    [RelayCommand]
    private Task PickSolidColor() => _owner.PickSolidColorAsync(this);

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is null)
        {
            return;
        }

        // Ticking a logo always asks for its file (decision M5b-4); unticking turns it off.
        if (e.PropertyName is nameof(CornerLogoOn) or nameof(CenterLogoOn))
        {
            var kind = e.PropertyName == nameof(CornerLogoOn) ? LogoKind.Corner : LogoKind.Center;
            if (kind == LogoKind.Corner ? CornerLogoOn : CenterLogoOn)
            {
                _ = _owner.ChooseLogoAsync(this, kind);
            }
            else
            {
                _owner.RowChanged(this);
            }

            return;
        }

        if (!NotLayout.Contains(e.PropertyName))
        {
            _owner.RowChanged(this);
        }
    }

    private static int ScaleOf(decimal? value) => value is { } v ? (int)Math.Clamp(Math.Round(v), DisplayLogo.MinScale, DisplayLogo.MaxScale) : 100;

    public static int ToInt(decimal? value) => value is { } v ? (int)Math.Clamp(Math.Round(v), int.MinValue / 4, int.MaxValue / 4) : 0;

    public static double? ToDouble(decimal? value) => value is { } v && v > 0 ? (double)v : null;

    /// <summary>A stored mm value for the table; one a decimal cannot hold (or not finite) is shown as not entered, never thrown at the start.</summary>
    public static decimal? ToDecimal(double? value) => value is { } v && double.IsFinite(v) && Math.Abs(v) < 1e15 ? (decimal)v : null;
}
