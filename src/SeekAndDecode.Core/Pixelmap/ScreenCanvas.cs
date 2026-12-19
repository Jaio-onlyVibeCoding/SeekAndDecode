using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace SeekAndDecode.Core.Pixelmap;

/// <summary>How many projector images cover a zone of the canvas (spec/56): one, two (a blend band) or four (where two bands cross).</summary>
public enum ZoneKind
{
    /// <summary>One image: no blend ("single").</summary>
    One = 1,

    /// <summary>Two images: a blend band ("double").</summary>
    Two = 2,

    /// <summary>Four images: where two bands cross ("quadruple").</summary>
    Four = 4,
}

/// <summary>A rectangle of the canvas covered by the same projectors (indices into <see cref="ScreenCanvas.Projectors"/>).</summary>
public sealed record ScreenZone(PixelRect Rect, ZoneKind Kind, IReadOnlyList<int> Projectors);

/// <summary>One projector image on the canvas: P1, P2 ... row by row from the top-left.</summary>
public sealed record ScreenProjector(int Index, int Column, int Row, PixelRect Rect, PatternColor Color)
{
    public string Id => string.Create(CultureInfo.InvariantCulture, $"P{Index + 1}");

    /// <summary>The id in file names: P01, P02 ...</summary>
    public string FileId => string.Create(CultureInfo.InvariantCulture, $"P{Index + 1:00}");
}

/// <summary>One axis of the array worked out: projectors on it, projector side, overlap and canvas in px, and the best-fit residual (target - canvas).</summary>
public sealed record ScreenAxis(int Count, int Projector, int Overlap, int Canvas, int Residual)
{
    /// <summary>The overlap in % of the projector image.</summary>
    public double OverlapPercent => Projector > 0 ? 100.0 * Overlap / Projector : 0;

    /// <summary>The step from one projector to the next.</summary>
    public int Step => Projector - Overlap;
}

/// <summary>The statistics of spec/56.</summary>
public sealed record ScreenStats(int Width, int Height, int Columns, int Rows, int ProjectorWidth, int ProjectorHeight, int OverlapH, int OverlapV,
    long TotalPixels, long RedundantPixels, double? PixelsPerMetre)
{
    /// <summary>"3648x1080 - 2x1 Projectors 1920x1080 - Overlap 192x0 px - 1000 px/m".</summary>
    public string Text
    {
        get
        {
            var sb = new StringBuilder(string.Create(CultureInfo.InvariantCulture,
                $"{Width}x{Height} - {Columns}x{Rows} Projectors {ProjectorWidth}x{ProjectorHeight} - Overlap {OverlapH}x{OverlapV} px"));
            if (PixelsPerMetre is { } ppm)
            {
                sb.Append(CultureInfo.InvariantCulture, $" - {ppm:0.#} px/m");
            }

            return sb.ToString();
        }
    }
}

/// <summary>
/// The Screen Builder model (spec/56): the projector array worked out from a layout (canvas, overlaps, best fit, zones, statistics, problems), the pattern
/// scene, the projector crops and the blend masks. Pure logic; never throws on bad input (it reports problems instead).
/// </summary>
public sealed class ScreenCanvas
{
    public const int MaxCellsPerSide = 1000;

    /// <summary>Zone colours (decision M5c-1): single dark grey, double blue, quadruple red.</summary>
    public static readonly PatternColor SingleZoneColor = new(0x40, 0x40, 0x40);

    public static readonly PatternColor DoubleZoneColor = new(0x20, 0x60, 0xC0);

    public static readonly PatternColor QuadZoneColor = new(0xC0, 0x30, 0x30);

    public static readonly PatternColor CentreLineColor = new(255, 255, 0);

    public static readonly PatternColor CrossColor = PatternColor.White;

    public static readonly PatternColor GridColor = PatternColor.White;

    /// <summary>Projector colours: neighbours, also diagonal ones, always differ with (column + 3 * row) mod 8.</summary>
    public static readonly IReadOnlyList<PatternColor> ProjectorColors =
    [
        new(230, 60, 60), new(60, 200, 60), new(60, 110, 240), new(230, 210, 50),
        new(50, 210, 220), new(220, 70, 220), new(240, 140, 40), new(150, 90, 240),
    ];

    private ScreenCanvas(ScreenLayout layout, ScreenAxis h, ScreenAxis v, IReadOnlyList<ScreenProjector> projectors, IReadOnlyList<ScreenZone> zones,
        IReadOnlyList<LedProblem> problems)
    {
        Layout = layout;
        Horizontal = h;
        Vertical = v;
        Projectors = projectors;
        Zones = zones;
        Problems = problems;
    }

    public ScreenLayout Layout { get; }

    public ScreenAxis Horizontal { get; }

    public ScreenAxis Vertical { get; }

    public int Width => Horizontal.Canvas;

    public int Height => Vertical.Canvas;

    /// <summary>Projector width and height after the orientation.</summary>
    public int ProjectorWidth => Horizontal.Projector;

    public int ProjectorHeight => Vertical.Projector;

    /// <summary>The projectors, row by row; empty when the inputs have an error.</summary>
    public IReadOnlyList<ScreenProjector> Projectors { get; }

    /// <summary>The zones (single, double, quadruple) that tile the canvas; empty when the inputs have an error.</summary>
    public IReadOnlyList<ScreenZone> Zones { get; }

    public IReadOnlyList<LedProblem> Problems { get; }

    public bool CanRender => !Problems.Any(p => p.IsError);

    public string ScreenName => string.IsNullOrWhiteSpace(Layout.Name) ? "Screen" : Layout.Name.Trim();

    private string SafeName => LedCanvas.SafeName(ScreenName);

    /// <summary>The canvas PNG name: <c>&lt;name&gt;_&lt;W&gt;x&lt;H&gt;.png</c>.</summary>
    public string CanvasFileName => string.Create(CultureInfo.InvariantCulture, $"{SafeName}_{Width}x{Height}.png");

    /// <summary>A projector crop PNG name: <c>&lt;name&gt;_P01.png</c>.</summary>
    public string ProjectorFileName(int index) => string.Create(CultureInfo.InvariantCulture, $"{SafeName}_P{index + 1:00}.png");

    /// <summary>A blend mask PNG name: <c>&lt;name&gt;_P01_mask.png</c>.</summary>
    public string MaskFileName(int index) => string.Create(CultureInfo.InvariantCulture, $"{SafeName}_P{index + 1:00}_mask.png");

    public ScreenStats Stats()
    {
        long total = (long)Horizontal.Count * Vertical.Count * ProjectorWidth * ProjectorHeight;
        return new ScreenStats(Width, Height, Horizontal.Count, Vertical.Count, ProjectorWidth, ProjectorHeight, Horizontal.Overlap, Vertical.Overlap,
            total, total - ((long)Width * Height), Layout.ScreenWidthM is { } m ? Width / m : null);
    }

    /// <summary>Builds the array. The layout is normalised first, so stored or typed values out of range never throw.</summary>
    public static ScreenCanvas Build(ScreenLayout layout)
    {
        layout = Normalize(layout);
        var problems = new List<LedProblem>();
        void Error(string field, string message) => problems.Add(new(field, message, true));

        var portrait = layout.Orientation == ProjectorOrientation.Portrait;
        var pw = portrait ? layout.ProjectorHeight : layout.ProjectorWidth;
        var ph = portrait ? layout.ProjectorWidth : layout.ProjectorHeight;
        if (layout.ProjectorWidth is < PatternScene.MinSide or > PatternScene.MaxSide)
        {
            Error("ProjectorWidth", $"The projector width must be {PatternScene.MinSide} to {PatternScene.MaxSide} px.");
        }

        if (layout.ProjectorHeight is < PatternScene.MinSide or > PatternScene.MaxSide)
        {
            Error("ProjectorHeight", $"The projector height must be {PatternScene.MinSide} to {PatternScene.MaxSide} px.");
        }

        if (layout.Columns is < 1 or > ScreenLayout.MaxGrid)
        {
            Error("Columns", $"Columns must be 1 to {ScreenLayout.MaxGrid}.");
        }

        if (layout.Rows is < 1 or > ScreenLayout.MaxGrid)
        {
            Error("Rows", $"Rows must be 1 to {ScreenLayout.MaxGrid}.");
        }

        pw = Math.Clamp(pw, PatternScene.MinSide, PatternScene.MaxSide);
        ph = Math.Clamp(ph, PatternScene.MinSide, PatternScene.MaxSide);
        var cols = Math.Clamp(layout.Columns, 1, ScreenLayout.MaxGrid);
        var rows = Math.Clamp(layout.Rows, 1, ScreenLayout.MaxGrid);
        var h = Axis(layout, cols, pw, layout.OverlapH, layout.TargetWidth, "OverlapH", "TargetWidth", "Horizontal", "wide", problems);
        var v = Axis(layout, rows, ph, layout.OverlapV, layout.TargetHeight, "OverlapV", "TargetHeight", "Vertical", "high", problems);

        if (layout.CellSize < ScreenLayout.MinCell)
        {
            Error("CellSize", $"The grid cell must be at least {ScreenLayout.MinCell} px.");
        }
        else if (Math.Max(Cells(h.Canvas, layout.CellSize), Cells(v.Canvas, layout.CellSize)) > MaxCellsPerSide)
        {
            Error("CellSize", $"The grid would have more than {MaxCellsPerSide} cells on a side: make the cell larger.");
        }

        if (problems.Any(p => p.IsError))
        {
            return new ScreenCanvas(layout, h, v, [], [], problems);
        }

        var projectors = new List<ScreenProjector>(cols * rows);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                projectors.Add(new ScreenProjector(projectors.Count, c, r, new PixelRect(c * h.Step, r * v.Step, pw, ph), ProjectorColors[(c + (3 * r)) % ProjectorColors.Count]));
            }
        }

        var zones = new List<ScreenZone>();
        foreach (var (y0, y1, ry) in Segments(v))
        {
            foreach (var (x0, x1, rx) in Segments(h))
            {
                var covering = new List<int>(4);
                foreach (var row in ry)
                {
                    foreach (var col in rx)
                    {
                        covering.Add((row * cols) + col);
                    }
                }

                zones.Add(new ScreenZone(new PixelRect(x0, y0, x1 - x0, y1 - y0), (ZoneKind)covering.Count, covering));
            }
        }

        return new ScreenCanvas(layout, h, v, projectors, zones, problems);
    }

    private static int Cells(int side, int cell) => (side + cell - 1) / cell;

    private static ScreenAxis Axis(ScreenLayout layout, int n, int p, double entered, int target, string overlapField, string targetField, string axisName,
        string sideWord, List<LedProblem> problems)
    {
        var half = p / 2;
        int overlap;
        var residual = 0;
        var lower = axisName.ToLowerInvariant();
        if (layout.Mode == ScreenMode.FitToTarget)
        {
            if (target is < PatternScene.MinSide or > PatternScene.MaxSide)
            {
                problems.Add(new(targetField, $"The target canvas must be {PatternScene.MinSide} to {PatternScene.MaxSide} px {sideWord}.", true));
                target = Math.Clamp(target, PatternScene.MinSide, PatternScene.MaxSide);
            }

            overlap = n == 1 ? 0 : (int)Math.Clamp(Math.Round(((double)n * p - target) / (n - 1), MidpointRounding.AwayFromZero), 0, half);
            var canvas = (n * p) - ((n - 1) * overlap);
            residual = target - canvas;
            if (residual != 0)
            {
                problems.Add(new(targetField, string.Create(CultureInfo.InvariantCulture,
                    $"Best fit: the canvas is {canvas} px {sideWord}, {Math.Abs(residual)} px {(residual > 0 ? "less" : "more")} than the target."), false));
            }
        }
        else
        {
            var percent = layout.OverlapUnit == OverlapUnit.Percent;
            overlap = percent ? ScreenLayout.OverlapPixels(entered, p) : (int)Math.Round(entered, MidpointRounding.AwayFromZero);
            if (n > 1 && (overlap < 0 || overlap > half))
            {
                problems.Add(new(overlapField, string.Create(CultureInfo.InvariantCulture,
                    $"The {lower} overlap must be 0 to {half} px{(percent ? " (0 to 50%)" : "")} (half the projector image)."), true));
            }

            overlap = n == 1 ? 0 : Math.Clamp(overlap, 0, half);
        }

        var side = (n * p) - ((n - 1) * overlap);
        if (side > PatternScene.MaxSide)
        {
            problems.Add(new(layout.Mode == ScreenMode.FitToTarget ? targetField : overlapField, string.Create(CultureInfo.InvariantCulture,
                $"The canvas would be {side} px {sideWord}: at most {PatternScene.MaxSide} px."), true));
        }

        if (n > 1)
        {
            var pct = 100.0 * overlap / p;
            if (pct < 10)
            {
                problems.Add(new(overlapField, string.Create(CultureInfo.InvariantCulture,
                    $"{axisName} overlap {overlap} px is {pct:0.#}% of the projector image: below 10% the seams can show."), false));
            }
            else if (pct > 25)
            {
                problems.Add(new(overlapField, string.Create(CultureInfo.InvariantCulture,
                    $"{axisName} overlap {overlap} px is {pct:0.#}% of the projector image: above 25% brightness and resolution are lost."), false));
            }
        }

        return new ScreenAxis(n, p, overlap, side, residual);
    }

    /// <summary>The pieces of an axis covered by the same projectors: start, end (exclusive) and the projector numbers on that axis.</summary>
    private static List<(int Start, int End, int[] Covering)> Segments(ScreenAxis axis)
    {
        var cuts = new SortedSet<int> { 0, axis.Canvas };
        for (var k = 0; k < axis.Count; k++)
        {
            cuts.Add(k * axis.Step);
            cuts.Add((k * axis.Step) + axis.Projector);
        }

        var list = new List<(int, int, int[])>();
        var points = cuts.Where(c => c >= 0 && c <= axis.Canvas).ToArray();
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var (a, b) = (points[i], points[i + 1]);
            var covering = Enumerable.Range(0, axis.Count).Where(k => k * axis.Step <= a && (k * axis.Step) + axis.Projector >= b).ToArray();
            list.Add((a, b, covering));
        }

        return list;
    }

    /// <summary>
    /// Repairs a stored layout: missing parts get their defaults, enums out of range go back to the default, colours that are not #RRGGBB are replaced,
    /// numbers that are not finite become 0, a screen width that is not positive is "not entered", the gamma is kept to 1.0 .. 3.0.
    /// </summary>
    public static ScreenLayout Normalize(ScreenLayout? layout)
    {
        layout ??= new ScreenLayout();
        var d = new ScreenLayout();
        return layout with
        {
            Name = layout.Name ?? "",
            Orientation = Enum.IsDefined(layout.Orientation) ? layout.Orientation : ProjectorOrientation.Landscape,
            OverlapUnit = Enum.IsDefined(layout.OverlapUnit) ? layout.OverlapUnit : OverlapUnit.Pixels,
            OverlapH = double.IsFinite(layout.OverlapH) ? layout.OverlapH : 0,
            OverlapV = double.IsFinite(layout.OverlapV) ? layout.OverlapV : 0,
            Mode = Enum.IsDefined(layout.Mode) ? layout.Mode : ScreenMode.FromProjectors,
            ScreenWidthM = layout.ScreenWidthM is { } m && double.IsFinite(m) && m > 0 && m <= 100_000 ? m : null,
            Background = Enum.IsDefined(layout.Background) ? layout.Background : ScreenBackground.Zones,
            Brightness = layout.Brightness is 100 or 50 or 25 ? layout.Brightness : 100,
            SolidColor = Hex(layout.SolidColor, d.SolidColor),
            CellSize = layout.CellSize <= 0 ? d.CellSize : layout.CellSize,
            Overlays = layout.Overlays ?? new ScreenOverlays(),
            TextColor = Hex(layout.TextColor, d.TextColor),
            Curve = Enum.IsDefined(layout.Curve) ? layout.Curve : BlendCurve.Gamma,
            Gamma = double.IsFinite(layout.Gamma) && layout.Gamma is >= ScreenLayout.MinGamma and <= ScreenLayout.MaxGamma ? layout.Gamma : ScreenLayout.DefaultGamma,
        };
    }

    private static string Hex(string? text, string fallback) => PatternColor.TryParse(text, out var c) ? c.ToHex() : fallback;

    // ---- Blend masks ----

    /// <summary>
    /// The light weight of pixel <paramref name="i"/> of a projector side <paramref name="side"/> px long along one axis (decision M5c-1): 1 outside the overlaps;
    /// across an overlap band of <paramref name="overlap"/> px, t = (j + 0.5) / overlap rising where a neighbour comes before, 1 - t falling where one comes after.
    /// </summary>
    public static double EdgeWeight(int i, int side, int overlap, bool neighbourBefore, bool neighbourAfter)
    {
        if (overlap <= 0)
        {
            return 1;
        }

        if (neighbourBefore && i < overlap)
        {
            return (i + 0.5) / overlap;
        }

        if (neighbourAfter && i >= side - overlap)
        {
            return 1 - ((i - (side - overlap) + 0.5) / overlap);
        }

        return 1;
    }

    /// <summary>The mask byte of a light weight: round(255 * weight ^ (1 / gamma)); the linear curve uses gamma 1.</summary>
    public static byte Encode(double weight, BlendCurve curve, double gamma)
    {
        weight = Math.Clamp(weight, 0, 1);
        var value = curve == BlendCurve.Linear || weight >= 1 ? weight : Math.Pow(weight, 1 / gamma);
        return (byte)Math.Round(255 * value, MidpointRounding.AwayFromZero);
    }

    /// <summary>The light weight of a projector's own pixel (x, y): the horizontal and vertical edge weights multiplied.</summary>
    public double MaskWeight(int projector, int x, int y)
    {
        var p = Projectors[projector];
        return EdgeWeight(x, ProjectorWidth, Horizontal.Overlap, p.Column > 0, p.Column < Horizontal.Count - 1)
            * EdgeWeight(y, ProjectorHeight, Vertical.Overlap, p.Row > 0, p.Row < Vertical.Count - 1);
    }

    /// <summary>The mask byte of a projector's own pixel (x, y).</summary>
    public byte MaskValue(int projector, int x, int y) => Encode(MaskWeight(projector, x, y), Layout.Curve, Layout.Gamma);

    /// <summary>Renders mask rows of a projector as grey RGBA words (R = G = B, alpha 255), <see cref="ProjectorWidth"/> words a row.</summary>
    public void RenderMaskRows(int projector, int y0, int rows, Span<uint> pixels)
    {
        var p = Projectors[projector];
        var width = ProjectorWidth;
        if (y0 < 0 || rows < 0 || y0 + rows > ProjectorHeight)
        {
            throw new ArgumentOutOfRangeException(nameof(rows), "The rows are outside the projector image.");
        }

        if (pixels.Length < width * rows)
        {
            throw new ArgumentException("The buffer is too small for the rows.", nameof(pixels));
        }

        // Rows outside a vertical band (weight 1) all share one row of values: worked out once, so Math.Pow runs only in the bands.
        var wx = new double[width];
        var plain = new uint[width];
        for (var x = 0; x < width; x++)
        {
            wx[x] = EdgeWeight(x, width, Horizontal.Overlap, p.Column > 0, p.Column < Horizontal.Count - 1);
            plain[x] = Grey(Encode(wx[x], Layout.Curve, Layout.Gamma));
        }

        for (var r = 0; r < rows; r++)
        {
            var wy = EdgeWeight(y0 + r, ProjectorHeight, Vertical.Overlap, p.Row > 0, p.Row < Vertical.Count - 1);
            var row = pixels.Slice(r * width, width);
            if (wy >= 1)
            {
                plain.CopyTo(row);
                continue;
            }

            for (var x = 0; x < width; x++)
            {
                row[x] = Grey(Encode(wx[x] * wy, Layout.Curve, Layout.Gamma));
            }
        }
    }

    private static uint Grey(byte g) => g | ((uint)g << 8) | ((uint)g << 16) | 0xFF000000u;

    /// <summary>Writes the blend mask of a projector as an 8-bit greyscale PNG at its native size (stream not closed; cancellation between bands).</summary>
    public void WriteMaskPng(int projector, Stream output, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        var width = ProjectorWidth;
        var band = new uint[width * PatternExporter.BandRows];
        using var png = new PngStreamWriter(output, width, ProjectorHeight, PngPixelFormat.Grey, CompressionLevel.Fastest);
        for (var y = 0; y < ProjectorHeight; y += PatternExporter.BandRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rows = Math.Min(PatternExporter.BandRows, ProjectorHeight - y);
            RenderMaskRows(projector, y, rows, band);
            png.WriteRows(band, rows);
            progress?.Report((double)(y + rows) / ProjectorHeight);
        }

        png.Finish();
    }

    /// <summary>The blend mask PNG of a projector, for the file exporter.</summary>
    public PatternPng MaskPng(int projector)
    {
        _ = Projectors[projector];
        return new PatternPng(ProjectorWidth, ProjectorHeight, (stream, progress, token) => WriteMaskPng(projector, stream, progress, token));
    }

    /// <summary>The crop PNG of a projector: the canvas scene seen through its rectangle, at its native size.</summary>
    public PatternPng CropPng(PatternScene scene, int projector) => PatternPng.Of(scene, CropView(projector));

    /// <summary>The part of the canvas a projector shows, at its native size (render the canvas scene with it for the crop PNG).</summary>
    public PatternView CropView(int projector)
    {
        var r = Projectors[projector].Rect;
        return new PatternView(1, r.X, r.Y, r.Width, r.Height);
    }

    // ---- Scene ----

    /// <summary>The middle of a span: its first pixel and thickness (2 px when the span is even, so the mark is symmetric).</summary>
    public static (int Start, int Thickness) Middle(int start, int length) => (start + ((length - 1) / 2), length % 2 == 0 ? 2 : 1);

    /// <summary>The scene of the whole canvas; black when the inputs have an error. Text needs a glyph source (null = no text).</summary>
    public PatternScene Scene(IGlyphSource? glyphs = null)
    {
        var shapes = new List<PatternShape>();
        var areas = new List<PatternArea>();
        var width = Math.Clamp(Width, PatternScene.MinSide, PatternScene.MaxSide);
        var height = Math.Clamp(Height, PatternScene.MinSide, PatternScene.MaxSide);
        if (CanRender)
        {
            AddContent(shapes, areas, glyphs);
        }

        return new PatternScene(width, height, PatternColor.Black, shapes, areas);
    }

    private void AddContent(List<PatternShape> shapes, List<PatternArea> areas, IGlyphSource? glyphs)
    {
        var layout = Layout;
        var overlays = layout.Overlays;
        var canvas = new PixelRect(0, 0, Width, Height);
        foreach (var p in Projectors)
        {
            areas.Add(new PatternArea(p.Id, p.Rect));
        }

        AddBackground(shapes);

        if (overlays.Grid)
        {
            var cell = layout.CellSize;
            for (var x = 0; x < Width; x += cell)
            {
                shapes.Add(new RectShape(new PixelRect(x, 0, 1, Height), GridColor));
            }

            for (var y = 0; y < Height; y += cell)
            {
                shapes.Add(new RectShape(new PixelRect(0, y, Width, 1), GridColor));
            }

            shapes.Add(new RectShape(new PixelRect(Width - 1, 0, 1, Height), GridColor));
            shapes.Add(new RectShape(new PixelRect(0, Height - 1, Width, 1), GridColor));
        }

        if (overlays.Diagonals)
        {
            shapes.Add(new LineShape(0, 0, Width, Height, 1, LedCanvas.DiagonalColor));
            shapes.Add(new LineShape(Width, 0, 0, Height, 1, LedCanvas.DiagonalColor));
        }

        if (overlays.Circles)
        {
            AddRing(shapes, canvas);
            foreach (var p in Projectors)
            {
                AddRing(shapes, p.Rect);
            }
        }

        if (overlays.Outlines)
        {
            foreach (var p in Projectors)
            {
                PatternDrawing.AddBorder(shapes, p.Rect, p.Color);
            }
        }

        if (overlays.CentreLines)
        {
            for (var k = 1; k < Horizontal.Count && Horizontal.Overlap > 0; k++)
            {
                var (x, t) = Middle(k * Horizontal.Step, Horizontal.Overlap);
                shapes.Add(new RectShape(new PixelRect(x, 0, t, Height), CentreLineColor));
            }

            for (var k = 1; k < Vertical.Count && Vertical.Overlap > 0; k++)
            {
                var (y, t) = Middle(k * Vertical.Step, Vertical.Overlap);
                shapes.Add(new RectShape(new PixelRect(0, y, Width, t), CentreLineColor));
            }
        }

        if (overlays.Crosses)
        {
            foreach (var z in Zones.Where(z => z.Kind != ZoneKind.One))
            {
                AddCrosses(shapes, z.Rect);
            }
        }

        if (glyphs is null)
        {
            return;
        }

        var textColor = PatternColor.ParseOr(layout.TextColor, PatternColor.White);
        if (overlays.Ids)
        {
            var size = Math.Max(7, (int)Math.Round(0.08 * Math.Min(ProjectorWidth, ProjectorHeight)));
            var m = glyphs.Metrics(size, true);
            var margin = (int)Math.Round(size * 0.3) + (overlays.Outlines ? 1 : 0);
            foreach (var p in Projectors)
            {
                var x = p.Rect.X + (p.Column > 0 ? Horizontal.Overlap : 0) + margin;
                var y = p.Rect.Y + (p.Row > 0 ? Vertical.Overlap : 0) + margin;
                PatternDrawing.AddText(shapes, glyphs, p.Id, size, true, x, y + m.Ascent, LedCanvas.NumberColor, layout.Shadow);
            }
        }

        if (overlays.Stats)
        {
            var text = Stats().Text;
            var margin = Math.Max(2, (int)Math.Round(LedCanvas.InfoSize(Height) * 0.25)) + 1;
            var size = PatternDrawing.FitSize(glyphs, text, LedCanvas.InfoSize(Height), false, (int)(Width * 0.95) - (2 * margin));
            if (size >= 7)
            {
                var m = glyphs.Metrics(size, false);
                PatternDrawing.AddText(shapes, glyphs, text, size, false, margin, Height - margin - m.Descent, textColor, layout.Shadow);
            }
        }

        // The name is drawn last: on top of everything, as in the Display Builder.
        if (overlays.Name)
        {
            var name = ScreenName;
            var size = PatternDrawing.FitSize(glyphs, name, LedCanvas.NameSize(Height), true, (int)(Width * 0.8));
            if (size >= 7)
            {
                var w = PatternDrawing.Measure(glyphs, name, size, true);
                PatternDrawing.AddText(shapes, glyphs, name, size, true, (Width - w) / 2, LedCanvas.NameBaseline(Height), textColor, layout.Shadow);
            }
        }
    }

    private void AddBackground(List<PatternShape> shapes)
    {
        var layout = Layout;
        var canvas = new PixelRect(0, 0, Width, Height);
        PatternColor Dim(PatternColor c) => LedCanvas.Dim(c, layout.Brightness);
        switch (layout.Background)
        {
            case ScreenBackground.Zones:
                foreach (var z in Zones)
                {
                    shapes.Add(new RectShape(z.Rect, Dim(ZoneColor(z.Kind))));
                }

                break;
            case ScreenBackground.ProjectorColours:
                foreach (var z in Zones)
                {
                    shapes.Add(new RectShape(z.Rect, Dim(Average(z.Projectors.Select(i => Projectors[i].Color)))));
                }

                break;
            case ScreenBackground.HueSweepHorizontal or ScreenBackground.HueSweepVertical:
                shapes.Add(new RampShape(canvas, RampKind.Hue, layout.Background == ScreenBackground.HueSweepVertical, 1));
                break;
            case ScreenBackground.GreyRampHorizontal or ScreenBackground.GreyRampVertical:
                shapes.Add(new RampShape(canvas, RampKind.Grey, layout.Background == ScreenBackground.GreyRampVertical, 1));
                break;
            case ScreenBackground.Solid:
                shapes.Add(new RectShape(canvas, PatternColor.ParseOr(layout.SolidColor, PatternColor.Black)));
                break;
            case ScreenBackground.Black:
                break;
            default:
                var kind = layout.Background switch
                {
                    ScreenBackground.Rainbow => DisplayBackground.Rainbow,
                    ScreenBackground.Checker => DisplayBackground.Checker,
                    ScreenBackground.RgbTiles => DisplayBackground.RgbTiles,
                    ScreenBackground.CmyTiles => DisplayBackground.CmyTiles,
                    _ => DisplayBackground.ColourTiles,
                };
                var cell = layout.CellSize;
                var columns = Cells(Width, cell);
                var rows = Cells(Height, cell);
                for (var r = 0; r < rows; r++)
                {
                    for (var c = 0; c < columns; c++)
                    {
                        if (LedCanvas.TileColor(kind, PatternColor.Black, new TileRef(c, r), columns) is { } color)
                        {
                            var x = c * cell;
                            var y = r * cell;
                            var rect = new PixelRect(x, y, Math.Min(cell, Width - x), Math.Min(cell, Height - y));
                            shapes.Add(new RectShape(rect, kind == DisplayBackground.Checker ? color : Dim(color)));
                        }
                    }
                }

                break;
        }
    }

    public static PatternColor ZoneColor(ZoneKind kind) => kind switch
    {
        ZoneKind.Two => DoubleZoneColor,
        ZoneKind.Four => QuadZoneColor,
        _ => SingleZoneColor,
    };

    private static PatternColor Average(IEnumerable<PatternColor> colors)
    {
        int r = 0, g = 0, b = 0, n = 0;
        foreach (var c in colors)
        {
            r += c.R;
            g += c.G;
            b += c.B;
            n++;
        }

        return n == 0 ? PatternColor.Black : new PatternColor((byte)Math.Round((double)r / n), (byte)Math.Round((double)g / n), (byte)Math.Round((double)b / n));
    }

    private static void AddRing(List<PatternShape> shapes, PixelRect r)
    {
        var small = Math.Min(r.Width, r.Height);
        shapes.Add(new RingShape(r.X + (r.Width / 2.0), r.Y + (r.Height / 2.0), (small / 2.0) - 0.5, 1, PatternColor.White));
    }

    /// <summary>
    /// White "+" marks in an overlap zone: one at the centre, or one per square piece along a long band (at most 5), so a rotation between two
    /// projectors shows too. Each mark sits on the middle pixel(s) of its piece, so in a band it lies on the centre line.
    /// </summary>
    private static void AddCrosses(List<PatternShape> shapes, PixelRect zone)
    {
        var shortSide = Math.Min(zone.Width, zone.Height);
        var longSide = Math.Max(zone.Width, zone.Height);
        if (shortSide < 3)
        {
            return;
        }

        var count = Math.Clamp(longSide / shortSide, 1, 5);
        var arm = Math.Max(1, (int)Math.Round(shortSide * 0.4));
        var vertical = zone.Height > zone.Width;
        for (var k = 0; k < count; k++)
        {
            var pieceStart = (int)((long)longSide * k / count);
            var pieceEnd = (int)((long)longSide * (k + 1) / count);
            var along = Middle((vertical ? zone.Y : zone.X) + pieceStart, pieceEnd - pieceStart);
            var across = Middle(vertical ? zone.X : zone.Y, shortSide);
            var (cx, tx) = vertical ? across : along;
            var (cy, ty) = vertical ? along : across;
            shapes.Add(new RectShape(Clip(new PixelRect(cx - arm, cy, (2 * arm) + tx, ty), zone), CrossColor));
            shapes.Add(new RectShape(Clip(new PixelRect(cx, cy - arm, tx, (2 * arm) + ty), zone), CrossColor));
        }
    }

    private static PixelRect Clip(PixelRect r, PixelRect bounds)
    {
        var x0 = Math.Max(r.X, bounds.X);
        var y0 = Math.Max(r.Y, bounds.Y);
        var x1 = Math.Min(r.Right, bounds.Right);
        var y1 = Math.Min(r.Bottom, bounds.Bottom);
        return new PixelRect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }
}
