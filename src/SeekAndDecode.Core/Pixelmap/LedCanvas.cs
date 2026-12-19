using System.Globalization;
using System.Text;

namespace SeekAndDecode.Core.Pixelmap;

/// <summary>A tile by its place in its display: column and row from 0 at the top-left.</summary>
public readonly record struct TileRef(int Column, int Row);

/// <summary>One tile of a display, in the display's own pixels (top-left of the display = 0, 0).</summary>
public sealed record LedTile(TileRef Ref, PixelRect Rect, string? Number);

/// <summary>A problem with the inputs: errors stop the export, warnings do not (spec/55: flagged in the UI, never an exception). Display is -1 for the canvas.</summary>
public sealed record LedProblem(string Field, string Message, bool IsError, int Display = -1);

/// <summary>The data of one display (spec/55 "Text"): size, tiles and, with the tile mm, metres and pixel pitch.</summary>
public sealed record LedDisplayStats(int Width, int Height, int Columns, int Rows, double? WidthM, double? HeightM, double? Pitch)
{
    public int Tiles => Columns * Rows;

    /// <summary>"1260x672 - 15x4 Tiles - 7.5x4 m - 5.95 PP" (PP = pixel pitch in mm, from the tile width only, decision M5b-8):
    /// metres when both tile mm are known, the pitch when the tile width in mm is known.</summary>
    public string Text
    {
        get
        {
            var sb = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"{Width}x{Height} - {Columns}x{Rows} Tiles"));
            if (WidthM is { } wm && HeightM is { } hm)
            {
                sb.Append(CultureInfo.InvariantCulture, $" - {wm:0.##}x{hm:0.##} m");
            }

            if (Pitch is { } pitch)
            {
                sb.Append(CultureInfo.InvariantCulture, $" - {pitch:0.##} PP");
            }

            return sb.ToString();
        }
    }
}

/// <summary>What a scene shows: the selected display alone at its own size, or the hidden canvas with every display side by side.</summary>
public enum LedSceneKind
{
    Display,
    Canvas,
}

/// <summary>What a scene needs from outside Core: the font (null = no text) and the decoded logo images by path (null or missing = no logo).</summary>
public sealed record LedResources(IGlyphSource? Glyphs, Func<string, PatternImage?>? Images)
{
    public static LedResources None { get; } = new(null, null);
}

/// <summary>One display worked out from its layout: tiles, numbers and data.</summary>
public sealed class LedDisplay
{
    private readonly Lazy<IReadOnlyList<LedTile>> _tiles;

    internal LedDisplay(int index, LedDisplayLayout layout, Func<IReadOnlyList<LedTile>> tiles, int width, int height, int canvasX, int tileCount)
    {
        Index = index;
        Layout = layout;
        _tiles = new Lazy<IReadOnlyList<LedTile>>(tiles, LazyThreadSafetyMode.ExecutionAndPublication);
        Width = width;
        Height = height;
        CanvasX = canvasX;
        TileCount = tileCount;
    }

    public int Index { get; }

    public LedDisplayLayout Layout { get; }

    /// <summary>The tiles, made the first time they are asked for (thread safe): with many tiles, ask off the UI thread.</summary>
    public IReadOnlyList<LedTile> Tiles => _tiles.Value;

    /// <summary>How many tiles <see cref="Tiles"/> holds, known without making them (0 for a display with an error).</summary>
    public int TileCount { get; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Where the display starts on the hidden canvas (the displays stand side by side).</summary>
    public int CanvasX { get; }

    public PixelRect Rect => new(CanvasX, 0, Width, Height);

    public string DisplayName => string.IsNullOrWhiteSpace(Layout.Name) ? string.Create(CultureInfo.InvariantCulture, $"Display {Index + 1}") : Layout.Name.Trim();

    /// <summary>The default PNG name (spec/55): <c>&lt;display name&gt;_&lt;W&gt;x&lt;H&gt;.png</c>.</summary>
    public string DefaultFileName => string.Create(CultureInfo.InvariantCulture, $"{LedCanvas.SafeName(DisplayName)}_{Width}x{Height}.png");

    public LedDisplayStats Stats()
    {
        var l = Layout;
        return new LedDisplayStats(Width, Height, l.Columns, l.Rows,
            l.TileWidthMm is { } wmm ? l.Columns * wmm / 1000 : null,
            l.TileHeightMm is { } hmm ? l.Rows * hmm / 1000 : null,
            l.TileWidthMm is { } pw && l.TileWidth > 0 ? pw / l.TileWidth : null);
    }

    /// <summary>The tile under a point in the display's own pixels, or null.</summary>
    public LedTile? TileAt(double x, double y) => Tiles.FirstOrDefault(t => t.Rect.Contains(x, y));
}

/// <summary>
/// The displays worked out from a layout (spec/55): sizes, problems, data and the pattern scenes to render.
/// Pure logic; never throws on bad input (it reports problems instead).
/// </summary>
public sealed class LedCanvas
{
    public const string CanvasName = "Canvas";

    private static readonly PatternColor CheckerA = new(0x60, 0x60, 0x60);
    private static readonly PatternColor CheckerB = new(0xA0, 0xA0, 0xA0);

    private static readonly PatternColor[] ColourTiles =
    [
        new(255, 0, 0), new(0, 255, 0), new(0, 0, 255), new(255, 255, 0), new(0, 255, 255), new(255, 0, 255),
    ];

    private static readonly PatternColor[] Rgb = [new(255, 0, 0), new(0, 255, 0), new(0, 0, 255)];
    private static readonly PatternColor[] Cmy = [new(0, 255, 255), new(255, 0, 255), new(255, 255, 0)];

    private static readonly PatternColor[] BorderColors =
    [
        new(255, 40, 40), new(40, 255, 40), new(40, 120, 255), new(255, 255, 40), new(40, 255, 255), new(255, 40, 255),
    ];

    /// <summary>The diagonals ("Cross"): white like the circle (user 2026-11-11, decision M5b-7).</summary>
    public static readonly PatternColor DiagonalColor = PatternColor.White;

    public static readonly PatternColor NumberColor = PatternColor.White;

    private LedCanvas(LedCanvasLayout layout, IReadOnlyList<LedDisplay> displays, int width, int height, IReadOnlyList<LedProblem> problems)
    {
        Layout = layout;
        Displays = displays;
        Width = width;
        Height = height;
        Problems = problems;
    }

    public LedCanvasLayout Layout { get; }

    public IReadOnlyList<LedDisplay> Displays { get; }

    /// <summary>Size of the hidden canvas: the displays side by side.</summary>
    public int Width { get; }

    public int Height { get; }

    public IReadOnlyList<LedProblem> Problems { get; }

    public LedDisplay Selected => Displays[Math.Clamp(Layout.Selected, 0, Displays.Count - 1)];

    /// <summary>True when the canvas can be rendered and saved: no error at all.</summary>
    public bool CanRender => !Problems.Any(p => p.IsError);

    /// <summary>True when the display has no error of its own, so it can be rendered and saved alone.</summary>
    public bool CanRenderDisplay(int index) => !Problems.Any(p => p.IsError && p.Display == index);

    /// <summary>The default PNG name of the canvas: <c>Canvas_&lt;W&gt;x&lt;H&gt;.png</c>.</summary>
    public string DefaultFileName => string.Create(CultureInfo.InvariantCulture, $"{CanvasName}_{Width}x{Height}.png");

    public static string SafeName(string? name)
    {
        var sb = new StringBuilder();
        foreach (var c in (name ?? "").Trim())
        {
            sb.Append(c < 32 || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) ? '_' : c);
        }

        var text = sb.ToString().TrimEnd('.', ' ');
        return text.Length == 0 ? "Display" : text;
    }

    /// <summary>Builds the displays. The layout is normalised first, so stored or typed values out of range never throw.</summary>
    public static LedCanvas Build(LedCanvasLayout layout)
    {
        layout = Normalize(layout);
        var problems = new List<LedProblem>();
        var displays = new List<LedDisplay>(layout.Displays.Count);
        long x = 0;
        for (var i = 0; i < layout.Displays.Count; i++)
        {
            var d = BuildDisplay(i, layout, (int)Math.Min(x, int.MaxValue / 2), problems);
            displays.Add(d);
            x += d.Width;
        }

        long height = displays.Max(d => (long)d.Height);
        if (x > PatternScene.MaxSide)
        {
            problems.Add(new("Canvas", $"Side by side the displays are {x} px wide: Save Canvas As needs at most {PatternScene.MaxSide} px.", true));
        }

        return new LedCanvas(layout, displays, (int)Math.Min(x, int.MaxValue / 2), (int)Math.Min(height, int.MaxValue / 2), problems);
    }

    private static LedDisplay BuildDisplay(int index, LedCanvasLayout canvas, int canvasX, List<LedProblem> problems)
    {
        var layout = canvas.Displays[index];
        var name = string.IsNullOrWhiteSpace(layout.Name) ? string.Create(CultureInfo.InvariantCulture, $"Display {index + 1}") : layout.Name.Trim();
        void Error(string field, string message) => problems.Add(new(field, $"{name}: {message}", true, index));

        if (layout.TileWidth is < LedDisplayLayout.MinTile or > PatternScene.MaxSide)
        {
            Error("TileWidth", $"tile width must be {LedDisplayLayout.MinTile} to {PatternScene.MaxSide} px.");
        }

        if (layout.TileHeight is < LedDisplayLayout.MinTile or > PatternScene.MaxSide)
        {
            Error("TileHeight", $"tile height must be {LedDisplayLayout.MinTile} to {PatternScene.MaxSide} px.");
        }

        if (layout.Columns is < 1 or > LedDisplayLayout.MaxGrid)
        {
            Error("Columns", $"columns must be 1 to {LedDisplayLayout.MaxGrid}.");
        }

        if (layout.Rows is < 1 or > LedDisplayLayout.MaxGrid)
        {
            Error("Rows", $"rows must be 1 to {LedDisplayLayout.MaxGrid}.");
        }

        var tw = Math.Clamp(layout.TileWidth, LedDisplayLayout.MinTile, PatternScene.MaxSide);
        var th = Math.Clamp(layout.TileHeight, LedDisplayLayout.MinTile, PatternScene.MaxSide);
        var cols = Math.Clamp(layout.Columns, 1, LedDisplayLayout.MaxGrid);
        var rows = Math.Clamp(layout.Rows, 1, LedDisplayLayout.MaxGrid);
        long w = (long)tw * cols;
        long h = (long)th * rows;
        if (w > PatternScene.MaxSide)
        {
            Error("Columns", $"it is {w} px wide: at most {PatternScene.MaxSide} px.");
        }
        else if (w < PatternScene.MinSide)
        {
            Error("Columns", $"it is {w} px wide: at least {PatternScene.MinSide} px.");
        }

        if (h > PatternScene.MaxSide)
        {
            Error("Rows", $"it is {h} px high: at most {PatternScene.MaxSide} px.");
        }
        else if (h < PatternScene.MinSide)
        {
            Error("Rows", $"it is {h} px high: at least {PatternScene.MinSide} px.");
        }

        // The tiles (up to 1000 x 1000, each with its number) are made only when asked, by the scene build, which runs off the UI thread
        // for a large display: building the canvas at every typed value stays cheap. A display with an error has no tiles at all.
        var hasError = problems.Any(p => p.IsError && p.Display == index);
        var numbering = (canvas.Numbering, canvas.StartCorner, canvas.Direction);
        IReadOnlyList<LedTile> MakeTiles()
        {
            if (hasError)
            {
                return [];
            }

            var numbers = Numbers(numbering.Numbering, numbering.StartCorner, numbering.Direction, cols, rows);
            var tiles = new List<LedTile>(cols * rows);
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var tref = new TileRef(c, r);
                    tiles.Add(new LedTile(tref, new PixelRect(c * tw, r * th, tw, th), numbers.GetValueOrDefault(tref)));
                }
            }

            return tiles;
        }

        return new LedDisplay(index, layout with { TileWidth = tw, TileHeight = th, Columns = cols, Rows = rows }, MakeTiles,
            (int)Math.Min(w, int.MaxValue / 2), (int)Math.Min(h, int.MaxValue / 2), canvasX, hasError ? 0 : cols * rows);
    }

    /// <summary>
    /// Repairs a stored or typed layout: missing parts get their defaults, enums out of range go back to the first value, colours that are not #RRGGBB are
    /// replaced by the default, the display count is kept to 1..64 and the selection inside it.
    /// </summary>
    public static LedCanvasLayout Normalize(LedCanvasLayout? layout)
    {
        layout ??= new LedCanvasLayout();
        var defaults = new LedCanvasLayout();
        var displays = layout.Displays.Where(d => d is not null).Take(LedCanvasLayout.MaxDisplays).Select(NormalizeDisplay).ToList();
        if (displays.Count == 0)
        {
            displays.Add(new LedDisplayLayout());
        }

        return layout with
        {
            Displays = [.. displays],
            Selected = Math.Clamp(layout.Selected, 0, displays.Count - 1),
            TextColor = Hex(layout.TextColor, defaults.TextColor),
            BorderStyle = Enum.IsDefined(layout.BorderStyle) ? layout.BorderStyle : BorderStyle.Alternating,
            BorderColor = Hex(layout.BorderColor, defaults.BorderColor),
            Numbering = Enum.IsDefined(layout.Numbering) ? layout.Numbering : TileNumbering.RowCommaColumn,
            StartCorner = Enum.IsDefined(layout.StartCorner) ? layout.StartCorner : StartCorner.TopLeft,
            Direction = Enum.IsDefined(layout.Direction) ? layout.Direction : NumberingDirection.Rows,
        };
    }

    private static LedDisplayLayout NormalizeDisplay(LedDisplayLayout display)
    {
        var defaults = new LedDisplayLayout();
        return display with
        {
            Name = display.Name ?? "",
            TileWidthMm = TileMm(display.TileWidthMm),
            TileHeightMm = TileMm(display.TileHeightMm),
            Background = Enum.IsDefined(display.Background) ? display.Background : DisplayBackground.ColourTiles,
            Brightness = display.Brightness is 100 or 50 or 25 ? display.Brightness : 100,
            SolidColor = Hex(display.SolidColor, defaults.SolidColor),
            Overlays = display.Overlays ?? new DisplayOverlays(),
            CornerLogo = NormalizeLogo(display.CornerLogo),
            CenterLogo = NormalizeLogo(display.CenterLogo),
        };
    }

    private static DisplayLogo NormalizeLogo(DisplayLogo? logo)
    {
        logo ??= new DisplayLogo();
        var path = string.IsNullOrWhiteSpace(logo.Path) ? null : logo.Path;
        return logo with
        {
            Path = path,
            On = logo.On && path is not null,
            Scale = logo.Scale is >= DisplayLogo.MinScale and <= DisplayLogo.MaxScale ? logo.Scale : 100,
        };
    }

    private static string Hex(string? text, string fallback) => PatternColor.TryParse(text, out var c) ? c.ToHex() : fallback;

    /// <summary>"A".."Z", "AA".."AZ", ... for 0, 1, 2 ...</summary>
    public static string Letters(int index)
    {
        var sb = new StringBuilder();
        var n = index + 1;
        while (n > 0)
        {
            n--;
            sb.Insert(0, (char)('A' + (n % 26)));
            n /= 26;
        }

        return sb.ToString();
    }

    /// <summary>Tile numbers by the numbering style.</summary>
    public static Dictionary<TileRef, string> Numbers(TileNumbering style, StartCorner corner, NumberingDirection direction, int columns, int rows)
    {
        var result = new Dictionary<TileRef, string>();
        if (style is not (TileNumbering.Sequential or TileNumbering.Serpentine))
        {
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < columns; c++)
                {
                    result[new TileRef(c, r)] = style switch
                    {
                        TileNumbering.RowCommaColumn => string.Create(CultureInfo.InvariantCulture, $"{r + 1},{c + 1}"),
                        TileNumbering.ColumnCommaRow => string.Create(CultureInfo.InvariantCulture, $"{c + 1},{r + 1}"),
                        TileNumbering.ColumnLetters => string.Create(CultureInfo.InvariantCulture, $"{Letters(c)}{r + 1}"),
                        TileNumbering.RowLetters => string.Create(CultureInfo.InvariantCulture, $"{Letters(r)}{c + 1}"),
                        _ => string.Create(CultureInfo.InvariantCulture, $"C{c + 1}R{r + 1}"),
                    };
                }
            }

            return result;
        }

        var byRows = direction == NumberingDirection.Rows;
        var fromRight = corner is StartCorner.TopRight or StartCorner.BottomRight;
        var fromBottom = corner is StartCorner.BottomLeft or StartCorner.BottomRight;
        var lines = byRows ? rows : columns;
        var along = byRows ? columns : rows;
        var reverseAlong = byRows ? fromRight : fromBottom;
        var reverseLines = byRows ? fromBottom : fromRight;
        var n = 1;
        for (var li = 0; li < lines; li++)
        {
            var line = reverseLines ? lines - 1 - li : li;
            var backwards = reverseAlong ^ (style == TileNumbering.Serpentine && li % 2 == 1);
            for (var ai = 0; ai < along; ai++)
            {
                var a = backwards ? along - 1 - ai : ai;
                result[byRows ? new TileRef(a, line) : new TileRef(line, a)] = n.ToString(CultureInfo.InvariantCulture);
                n++;
            }
        }

        return result;
    }

    /// <summary>The tile colour of a tile background at full brightness; null for the sweeps and ramps (drawn over the whole display) and black.</summary>
    public static PatternColor? TileColor(DisplayBackground background, PatternColor solid, TileRef tile, int columns) => background switch
    {
        DisplayBackground.ColourTiles => ColourTiles[((tile.Column % 6) + (2 * (tile.Row % 3))) % 6],
        DisplayBackground.Rainbow => PatternColor.FromHsv(360.0 * tile.Column / Math.Max(1, columns), 0.85, tile.Row % 2 == 0 ? 1 : 0.7),
        DisplayBackground.Checker => (tile.Column + tile.Row) % 2 == 0 ? CheckerA : CheckerB,
        DisplayBackground.RgbTiles => Rgb[(tile.Column + tile.Row) % 3],
        DisplayBackground.CmyTiles => Cmy[(tile.Column + tile.Row) % 3],
        DisplayBackground.Solid => solid,
        _ => null,
    };

    /// <summary>The colour at a brightness of 100, 50 or 25 %.</summary>
    public static PatternColor Dim(PatternColor c, int brightness)
    {
        if (brightness >= 100)
        {
            return c;
        }

        byte D(byte v) => (byte)Math.Round(v * brightness / 100.0);
        return new PatternColor(D(c.R), D(c.G), D(c.B));
    }

    /// <summary>Font size of the tile numbers: a fifth of the tile's short side (the pixl example), smaller when the text would not fit; 0 under 7 px.</summary>
    public static int NumberSize(int tileWidth, int tileHeight) => Math.Max(0, (int)Math.Round(0.2 * Math.Min(tileWidth, tileHeight)));

    /// <summary>Font size of the display name: 17 % of the display height, at most 80 % of its width.</summary>
    public static int NameSize(int displayHeight) => (int)Math.Round(0.17 * displayHeight);

    /// <summary>Font size of the data text: 3.5 % of the display height, at least 9 px.</summary>
    public static int InfoSize(int displayHeight) => Math.Max(9, (int)Math.Round(0.035 * displayHeight));

    /// <summary>Where the corner logos sit: half a tile from the two edges (decision M5b-4).</summary>
    public static (int X, int Y) LogoMargin(LedDisplayLayout display) => (display.TileWidth / 2, display.TileHeight / 2);

    /// <summary>The baseline of the display name: 40 % of the display height (the centre logo hangs under it).</summary>
    public static int NameBaseline(int displayHeight) => (int)Math.Round(0.40 * displayHeight);

    /// <summary>
    /// The top of the centre logo: under the descenders of the name at its full size (g, p, y), plus 2 % of the height, so a lower-case name never touches it.
    /// Without a font the descent is taken as 22 % of the name size, about Arial's.
    /// </summary>
    public static int CenterLogoTop(int displayHeight, IGlyphSource? glyphs)
    {
        var size = NameSize(displayHeight);
        var descent = glyphs is not null && size > 0 ? glyphs.Metrics(size, true).Descent : 0.22 * size;
        return NameBaseline(displayHeight) + (int)Math.Ceiling(descent) + Math.Max(1, (int)Math.Round(0.02 * displayHeight));
    }

    /// <summary>The scene to render: the selected display alone at its own size, or the canvas with every display side by side. Black when it cannot render.</summary>
    public PatternScene Scene(LedSceneKind kind, LedResources? resources = null)
    {
        resources ??= LedResources.None;
        var shapes = new List<PatternShape>();
        var areas = new List<PatternArea>();
        if (kind == LedSceneKind.Display)
        {
            var d = Selected;
            if (CanRenderDisplay(d.Index))
            {
                AddDisplay(shapes, areas, d, 0, resources);
            }

            return new PatternScene(Math.Clamp(d.Width, PatternScene.MinSide, PatternScene.MaxSide), Math.Clamp(d.Height, PatternScene.MinSide, PatternScene.MaxSide),
                PatternColor.Black, shapes, areas);
        }

        if (CanRender)
        {
            foreach (var d in Displays)
            {
                AddDisplay(shapes, areas, d, d.CanvasX, resources);
            }
        }

        return new PatternScene(Math.Clamp(Width, PatternScene.MinSide, PatternScene.MaxSide), Math.Clamp(Height, PatternScene.MinSide, PatternScene.MaxSide),
            PatternColor.Black, shapes, areas);
    }

    private void AddDisplay(List<PatternShape> shapes, List<PatternArea> areas, LedDisplay d, int ox, LedResources resources)
    {
        var layout = d.Layout;
        var overlays = layout.Overlays;
        var rect = new PixelRect(ox, 0, d.Width, d.Height);
        var solid = PatternColor.ParseOr(layout.SolidColor, PatternColor.Black);
        var dimmed = layout.Background is DisplayBackground.ColourTiles or DisplayBackground.Rainbow or DisplayBackground.RgbTiles or DisplayBackground.CmyTiles;
        foreach (var tile in d.Tiles)
        {
            var r = tile.Rect.Offset(ox, 0);
            areas.Add(new PatternArea(string.Create(CultureInfo.InvariantCulture, $"{d.Index}:{tile.Ref.Column},{tile.Ref.Row}"), r));
            if (TileColor(layout.Background, solid, tile.Ref, layout.Columns) is { } color)
            {
                shapes.Add(new RectShape(r, dimmed ? Dim(color, layout.Brightness) : color));
            }
        }

        switch (layout.Background)
        {
            case DisplayBackground.HueSweepHorizontal or DisplayBackground.HueSweepVertical:
                shapes.Add(new RampShape(rect, RampKind.Hue, layout.Background == DisplayBackground.HueSweepVertical, 1));
                break;
            case DisplayBackground.GreyRampHorizontal or DisplayBackground.GreyRampVertical:
                shapes.Add(new RampShape(rect, RampKind.Grey, layout.Background == DisplayBackground.GreyRampVertical, 1));
                break;
        }

        if (overlays.Borders)
        {
            foreach (var tile in d.Tiles)
            {
                var color = Layout.BorderStyle switch
                {
                    BorderStyle.White => PatternColor.White,
                    BorderStyle.Color => PatternColor.ParseOr(Layout.BorderColor, PatternColor.White),
                    _ => BorderColors[(tile.Ref.Column + (2 * tile.Ref.Row)) % BorderColors.Length],
                };
                AddBorder(shapes, tile.Rect.Offset(ox, 0), color);
            }
        }

        if (overlays.Diagonals)
        {
            shapes.Add(new LineShape(rect.X, rect.Y, rect.Right, rect.Bottom, 1, DiagonalColor));
            shapes.Add(new LineShape(rect.Right, rect.Y, rect.X, rect.Bottom, 1, DiagonalColor));
        }

        if (overlays.Circle)
        {
            var small = Math.Min(rect.Width, rect.Height);
            shapes.Add(new RingShape(rect.X + (rect.Width / 2.0), rect.Y + (rect.Height / 2.0), (small / 2.0) - 0.5, 1, PatternColor.White));
        }

        var glyphs = resources.Glyphs;
        if (overlays.Numbers && glyphs is not null && d.Tiles.Count > 0)
        {
            var size = NumberSize(layout.TileWidth, layout.TileHeight);
            var margin = Math.Max(2, (int)Math.Round(size * 0.15)) + (overlays.Borders ? 1 : 0);
            foreach (var tile in d.Tiles)
            {
                if (tile.Number is not { } text)
                {
                    continue;
                }

                var r = tile.Rect.Offset(ox, 0);
                var fit = FitSize(glyphs, text, size, false, r.Width - (2 * margin));
                if (fit < 7)
                {
                    continue;
                }

                var m = glyphs.Metrics(fit, false);
                AddText(shapes, glyphs, text, fit, false, r.X + margin, r.Y + margin + m.Ascent, NumberColor);
            }
        }

        var textColor = PatternColor.ParseOr(Layout.TextColor, PatternColor.White);
        var images = resources.Images;
        if (layout.CenterLogo.On && images?.Invoke(layout.CenterLogo.Path!) is { } center)
        {
            var scale = layout.CenterLogo.Scale / 100.0;
            var top = rect.Y + CenterLogoTop(d.Height, glyphs);
            shapes.Add(new ImageShape(Math.Round(rect.X + ((rect.Width - (center.Width * scale)) / 2)), top, scale, center));
        }

        if (layout.CornerLogo.On && images?.Invoke(layout.CornerLogo.Path!) is { } corner)
        {
            var scale = layout.CornerLogo.Scale / 100.0;
            var (mx, my) = LogoMargin(layout);
            shapes.Add(new ImageShape(rect.X + mx, rect.Y + my, scale, corner));
            shapes.Add(new ImageShape(Math.Round(rect.Right - mx - (corner.Width * scale)), Math.Round(rect.Bottom - my - (corner.Height * scale)), scale, corner));
        }

        if (overlays.Info && glyphs is not null)
        {
            var text = d.Stats().Text;
            var margin = Math.Max(2, (int)Math.Round(InfoSize(d.Height) * 0.25)) + (overlays.Borders ? 1 : 0);
            var size = FitSize(glyphs, text, InfoSize(d.Height), false, (int)(d.Width * 0.95) - (2 * margin));
            if (size >= 7)
            {
                var m = glyphs.Metrics(size, false);
                AddText(shapes, glyphs, text, size, false, rect.X + margin, rect.Bottom - margin - m.Descent, textColor);
            }
        }

        // The display name is drawn last: on top of everything (decision M5b-4).
        if (overlays.Name && glyphs is not null)
        {
            var name = d.DisplayName;
            var size = FitSize(glyphs, name, NameSize(d.Height), true, (int)(d.Width * 0.8));
            if (size >= 7)
            {
                var width = Measure(glyphs, name, size, true);
                AddText(shapes, glyphs, name, size, true, rect.X + ((rect.Width - width) / 2), rect.Y + NameBaseline(d.Height), textColor);
            }
        }
    }

    /// <summary>The width of a text in pixels at a font size.</summary>
    public static double Measure(IGlyphSource glyphs, string text, int size, bool bold) => PatternDrawing.Measure(glyphs, text, size, bold);

    /// <summary>The font size, at most <paramref name="size"/>, at which the text is at most <paramref name="maxWidth"/> wide.</summary>
    public static int FitSize(IGlyphSource glyphs, string text, int size, bool bold, int maxWidth) => PatternDrawing.FitSize(glyphs, text, size, bold, maxWidth);

    private void AddText(List<PatternShape> shapes, IGlyphSource glyphs, string text, int size, bool bold, double x, double baseline, PatternColor color) =>
        PatternDrawing.AddText(shapes, glyphs, text, size, bold, x, baseline, color, Layout.Shadow);

    private static void AddBorder(List<PatternShape> shapes, PixelRect r, PatternColor color) => PatternDrawing.AddBorder(shapes, r, color);

    private static double? TileMm(double? value) => value is { } v && double.IsFinite(v) && v > 0 && v <= LedDisplayLayout.MaxTileMm ? v : null;
}
