namespace SeekAndDecode.Core.Pixelmap;

/// <summary>What fills a display behind the overlays (spec/55 "Backgrounds"). Brightness applies to the tile colours.</summary>
public enum DisplayBackground
{
    /// <summary>Saturated primaries and secondaries, never the same next to each other.</summary>
    ColourTiles,

    /// <summary>Hue by column, lighter and darker by row.</summary>
    Rainbow,

    /// <summary>Two greys alternating.</summary>
    Checker,

    /// <summary>Red, green and blue tiles in turn.</summary>
    RgbTiles,

    /// <summary>Cyan, magenta and yellow tiles in turn.</summary>
    CmyTiles,

    HueSweepHorizontal,
    HueSweepVertical,
    GreyRampHorizontal,
    GreyRampVertical,

    /// <summary>The display's solid colour everywhere.</summary>
    Solid,

    Black,
}

public enum TileNumbering
{
    /// <summary>"C3R2": column and row, counted from the top-left tile.</summary>
    ColumnRow,

    /// <summary>"2,3": row then column.</summary>
    RowCommaColumn,

    /// <summary>"3,2": column then row.</summary>
    ColumnCommaRow,

    /// <summary>"C2": column letter, row number.</summary>
    ColumnLetters,

    /// <summary>"B3": row letter, column number.</summary>
    RowLetters,

    /// <summary>1, 2, 3 ... line after line from the start corner.</summary>
    Sequential,

    /// <summary>1, 2, 3 ... back and forth (snake), as data cables usually run.</summary>
    Serpentine,
}

public enum StartCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>Whether sequential and serpentine numbers run along rows or along columns.</summary>
public enum NumberingDirection
{
    Rows,
    Columns,
}

public enum BorderStyle
{
    /// <summary>Every tile's edges in a bright colour of its own, so two neighbours show two colours.</summary>
    Alternating,

    White,

    /// <summary>The chosen border colour.</summary>
    Color,
}

/// <summary>The overlays of one display (spec/55 "Overlays"), each on or off: the check columns of the displays table.</summary>
public sealed record DisplayOverlays
{
    /// <summary>Tile borders ("Grid").</summary>
    public bool Borders { get; init; } = true;

    /// <summary>Tile numbers ("IDs").</summary>
    public bool Numbers { get; init; } = true;

    /// <summary>The display name, large.</summary>
    public bool Name { get; init; } = true;

    public bool Circle { get; init; } = true;

    /// <summary>The two diagonals ("Cross").</summary>
    public bool Diagonals { get; init; } = true;

    /// <summary>The data text at the bottom-left ("Stats").</summary>
    public bool Info { get; init; } = true;
}

/// <summary>
/// A logo of a display (decision M5b-4): on when <see cref="On"/> and a readable image is at <see cref="Path"/>; <see cref="Scale"/> in % of the image's own pixels.
/// </summary>
public sealed record DisplayLogo
{
    public const int MinScale = 1;
    public const int MaxScale = 1000;

    public bool On { get; init; }

    public string? Path { get; init; }

    public int Scale { get; init; } = 100;
}

/// <summary>One display (LED wall or screen): one row of the displays table.</summary>
public sealed record LedDisplayLayout
{
    public const int MaxGrid = 1000;
    public const int MinTile = 2;

    public string Name { get; init; } = "Display 1";

    public int TileWidth { get; init; } = 128;

    public int TileHeight { get; init; } = 128;

    /// <summary>Largest physical tile side accepted, in mm (the table field has the same maximum).</summary>
    public const double MaxTileMm = 10000;

    /// <summary>Physical tile size for metres and pixel pitch; null, not positive or above <see cref="MaxTileMm"/> = not entered.</summary>
    public double? TileWidthMm { get; init; }

    public double? TileHeightMm { get; init; }

    public int Columns { get; init; } = 8;

    public int Rows { get; init; } = 4;

    public DisplayBackground Background { get; init; } = DisplayBackground.ColourTiles;

    /// <summary>100, 50 or 25 (%), for the tile colour backgrounds.</summary>
    public int Brightness { get; init; } = 25;

    /// <summary>#RRGGBB of <see cref="DisplayBackground.Solid"/>.</summary>
    public string SolidColor { get; init; } = "#1E5AA8";

    public DisplayOverlays Overlays { get; init; } = new();

    public DisplayLogo CornerLogo { get; init; } = new();

    public DisplayLogo CenterLogo { get; init; } = new();
}

/// <summary>
/// Everything the Display Builder draws (spec/55): the displays and the settings shared by all of them. The canvas is hidden (decision M5b-4): the displays
/// stand side by side on it. Saved in settings, so every member has a safe default and <see cref="LedCanvas.Normalize"/> repairs bad values.
/// </summary>
public sealed record LedCanvasLayout
{
    public const int MaxDisplays = 64;

    public Collections.EquatableArray<LedDisplayLayout> Displays { get; init; } = [new()];

    /// <summary>The display shown in the preview and saved by Save Display As.</summary>
    public int Selected { get; init; }

    /// <summary>Colour of the display name and data text; default amber. Tile numbers are white.</summary>
    public string TextColor { get; init; } = "#DCB422";

    public bool Shadow { get; init; } = true;

    public BorderStyle BorderStyle { get; init; } = BorderStyle.Alternating;

    public string BorderColor { get; init; } = "#FFFFFF";

    public TileNumbering Numbering { get; init; } = TileNumbering.RowCommaColumn;

    public StartCorner StartCorner { get; init; } = StartCorner.TopLeft;

    public NumberingDirection Direction { get; init; } = NumberingDirection.Rows;
}
