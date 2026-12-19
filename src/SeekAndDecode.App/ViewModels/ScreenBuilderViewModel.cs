using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Pixelmap;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>A projector resolution in the preset list: built in (spec/56) or saved by the user.</summary>
public sealed record ProjectorPresetItem(int Width, int Height, bool IsUser)
{
    public string Label => string.Create(CultureInfo.InvariantCulture, $"{Width}x{Height}{(IsUser ? " (saved)" : "")}");

    public override string ToString() => Label;
}

/// <summary>A background of the list with its brightness: "Zones", "50% Zones" ... (decision M5c-1).</summary>
public readonly record struct ScreenBackgroundOption(ScreenBackground Background, int Brightness);

/// <summary>
/// The Screen Builder (spec/56, decision M5c-1): one array of identical projectors with edge-blend overlaps, the live preview of the canvas, the data and
/// the problems under it, and the saves (canvas, one crop per projector, one blend mask per projector). Every change rebuilds the array in Core and is
/// remembered in settings.
/// </summary>
public sealed partial class ScreenBuilderViewModel : PixelmapToolViewModel
{
    /// <summary>A canvas taller than this, or with more grid cells than <see cref="InlineSceneCells"/>, builds its scene off the UI thread (large glyphs, many cells).</summary>
    public const int InlineSceneHeight = 2160;

    public const int InlineSceneCells = 2000;

    private bool _loading;

    public ScreenBuilderViewModel(SettingsService settings, IPatternExporter? exporter, PixelmapServices? services, IShellLauncher? shell, IAppLog log)
        : base(settings, exporter, services, shell, log)
    {
        Canvas = ScreenCanvas.Build(new ScreenLayout());
        Load();
        Settings.Reset += (_, _) => Load();
    }

    protected override string ToolName => "Screen Builder";

    public static IReadOnlyList<ProjectorPresetItem> BuiltInPresets { get; } = [new(1920, 1080, false), new(1920, 1200, false), new(3840, 2160, false)];

    public static IReadOnlyList<Choice<ProjectorOrientation>> OrientationChoices { get; } =
        [new(ProjectorOrientation.Landscape, "Landscape"), new(ProjectorOrientation.Portrait, "Portrait")];

    public static IReadOnlyList<Choice<OverlapUnit>> OverlapUnitChoices { get; } = [new(OverlapUnit.Pixels, "px"), new(OverlapUnit.Percent, "%")];

    public static IReadOnlyList<Choice<ScreenMode>> ModeChoices { get; } =
        [new(ScreenMode.FromProjectors, "From projectors"), new(ScreenMode.FitToTarget, "Fit to target canvas")];

    public static IReadOnlyList<Choice<BlendCurve>> CurveChoices { get; } = [new(BlendCurve.Gamma, "Gamma"), new(BlendCurve.Linear, "Linear")];

    public static IReadOnlyList<Choice<ScreenBackgroundOption>> BackgroundChoices { get; } =
    [
        new(new(ScreenBackground.Zones, 100), "Zones"), new(new(ScreenBackground.Zones, 50), "50% Zones"), new(new(ScreenBackground.Zones, 25), "25% Zones"),
        new(new(ScreenBackground.ProjectorColours, 100), "Projector colours"), new(new(ScreenBackground.ProjectorColours, 50), "50% Projector colours"),
        new(new(ScreenBackground.ProjectorColours, 25), "25% Projector colours"),
        new(new(ScreenBackground.ColourTiles, 100), "Colour"), new(new(ScreenBackground.ColourTiles, 50), "50% Colour"), new(new(ScreenBackground.ColourTiles, 25), "25% Colour"),
        new(new(ScreenBackground.Rainbow, 100), "Rainbow"), new(new(ScreenBackground.Rainbow, 50), "50% Rainbow"), new(new(ScreenBackground.Rainbow, 25), "25% Rainbow"),
        new(new(ScreenBackground.RgbTiles, 100), "RGB"), new(new(ScreenBackground.CmyTiles, 100), "CMY"), new(new(ScreenBackground.Checker, 100), "Checker"),
        new(new(ScreenBackground.HueSweepHorizontal, 100), "Hue sweep H"), new(new(ScreenBackground.HueSweepVertical, 100), "Hue sweep V"),
        new(new(ScreenBackground.GreyRampHorizontal, 100), "Grey ramp H"), new(new(ScreenBackground.GreyRampVertical, 100), "Grey ramp V"),
        new(new(ScreenBackground.Solid, 100), "Solid colour"), new(new(ScreenBackground.Black, 100), "Black"),
    ];

    /// <summary>The built-in presets, then the user's.</summary>
    public ObservableCollection<ProjectorPresetItem> Presets { get; } = [];

    /// <summary>The array as built from the inputs.</summary>
    [ObservableProperty]
    public partial ScreenCanvas Canvas { get; private set; }

    /// <summary>The preset matching the projector size; null = custom (the list shows "Custom").</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemovePresetCommand))]
    public partial ProjectorPresetItem? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial string ScreenName { get; set; } = "";

    [ObservableProperty]
    public partial decimal? ProjectorWidth { get; set; }

    [ObservableProperty]
    public partial decimal? ProjectorHeight { get; set; }

    [ObservableProperty]
    public partial Choice<ProjectorOrientation> OrientationChoice { get; set; } = OrientationChoices[0];

    [ObservableProperty]
    public partial decimal? Columns { get; set; }

    [ObservableProperty]
    public partial decimal? Rows { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFit), nameof(IsFromProjectors))]
    public partial Choice<ScreenMode> ModeChoice { get; set; } = ModeChoices[0];

    public bool IsFit => ModeChoice.Value == ScreenMode.FitToTarget;

    public bool IsFromProjectors => !IsFit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlapIncrement))]
    public partial Choice<OverlapUnit> OverlapUnitChoice { get; set; } = OverlapUnitChoices[0];

    /// <summary>Whole pixels, or tenths of a %.</summary>
    public decimal OverlapIncrement => OverlapUnitChoice.Value == OverlapUnit.Percent ? 0.1m : 1m;

    [ObservableProperty]
    public partial decimal? OverlapH { get; set; }

    [ObservableProperty]
    public partial decimal? OverlapV { get; set; }

    [ObservableProperty]
    public partial decimal? TargetWidth { get; set; }

    [ObservableProperty]
    public partial decimal? TargetHeight { get; set; }

    /// <summary>Physical screen width in metres (optional).</summary>
    [ObservableProperty]
    public partial decimal? ScreenWidthM { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesSolid), nameof(UsesCells))]
    public partial Choice<ScreenBackgroundOption> BackgroundChoice { get; set; } = BackgroundChoices[0];

    public bool UsesSolid => BackgroundChoice.Value.Background == ScreenBackground.Solid;

    /// <summary>The cell size matters for the grid and the cell backgrounds.</summary>
    public bool UsesCells => ShowGrid || BackgroundChoice.Value.Background is ScreenBackground.ColourTiles or ScreenBackground.Rainbow
        or ScreenBackground.Checker or ScreenBackground.RgbTiles or ScreenBackground.CmyTiles;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SolidBrush))]
    public partial string SolidColor { get; set; } = "#1E5AA8";

    public IBrush SolidBrush => Swatch(SolidColor);

    [ObservableProperty]
    public partial decimal? CellSize { get; set; }

    [ObservableProperty]
    public partial bool ShowIds { get; set; }

    [ObservableProperty]
    public partial bool ShowOutlines { get; set; }

    [ObservableProperty]
    public partial bool ShowCentreLines { get; set; }

    [ObservableProperty]
    public partial bool ShowCrosses { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesCells))]
    public partial bool ShowGrid { get; set; }

    [ObservableProperty]
    public partial bool ShowCircles { get; set; }

    [ObservableProperty]
    public partial bool ShowDiagonals { get; set; }

    [ObservableProperty]
    public partial bool ShowName { get; set; }

    [ObservableProperty]
    public partial bool ShowStats { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextBrush))]
    public partial string TextColor { get; set; } = "#DCB422";

    public IBrush TextBrush => Swatch(TextColor);

    [ObservableProperty]
    public partial bool Shadow { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesGamma))]
    public partial Choice<BlendCurve> CurveChoice { get; set; } = CurveChoices[0];

    public bool UsesGamma => CurveChoice.Value == BlendCurve.Gamma;

    [ObservableProperty]
    public partial decimal? Gamma { get; set; }

    /// <summary>The overlaps in pixels and %: "= 288 x 0 px (15% x 0%)", the solved ones in Fit to target.</summary>
    [ObservableProperty]
    public partial string OverlapText { get; private set; } = "";

    /// <summary>The canvas size and, in Fit to target, the residual: "Canvas 3552x1080" or "Canvas 3646x1080 - 2 px missing across".</summary>
    [ObservableProperty]
    public partial string CanvasText { get; private set; } = "";

    /// <summary>The data: "3648x1080 - 2x1 Projectors 1920x1080 - Overlap 192x0 px".</summary>
    [ObservableProperty]
    public partial string DataText { get; private set; } = "";

    public bool CanSave => CanExport && Canvas.CanRender;

    protected override void OnExportStateChanged() => RefreshSaveState();

    partial void OnCanvasChanged(ScreenCanvas value) => RefreshSaveState();

    private void RefreshSaveState()
    {
        OnPropertyChanged(nameof(CanSave));
        SaveCanvasAsCommand.NotifyCanExecuteChanged();
        SaveProjectorsCommand.NotifyCanExecuteChanged();
        SaveMasksCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The layout the inputs describe now.</summary>
    public ScreenLayout CurrentLayout()
    {
        var d = new ScreenLayout();
        return new ScreenLayout
        {
            Name = ScreenName ?? "",
            ProjectorWidth = DisplayRowViewModel.ToInt(ProjectorWidth),
            ProjectorHeight = DisplayRowViewModel.ToInt(ProjectorHeight),
            Orientation = OrientationChoice.Value,
            Columns = DisplayRowViewModel.ToInt(Columns),
            Rows = DisplayRowViewModel.ToInt(Rows),
            OverlapUnit = OverlapUnitChoice.Value,
            OverlapH = (double)(OverlapH ?? 0),
            OverlapV = (double)(OverlapV ?? 0),
            Mode = ModeChoice.Value,
            TargetWidth = DisplayRowViewModel.ToInt(TargetWidth),
            TargetHeight = DisplayRowViewModel.ToInt(TargetHeight),
            ScreenWidthM = DisplayRowViewModel.ToDouble(ScreenWidthM),
            Background = BackgroundChoice.Value.Background,
            Brightness = BackgroundChoice.Value.Brightness,
            SolidColor = PatternColor.TryParse(SolidColor, out var sc) ? sc.ToHex() : d.SolidColor,
            CellSize = DisplayRowViewModel.ToInt(CellSize),
            Overlays = new ScreenOverlays
            {
                Ids = ShowIds, Outlines = ShowOutlines, CentreLines = ShowCentreLines, Crosses = ShowCrosses, Grid = ShowGrid,
                Circles = ShowCircles, Diagonals = ShowDiagonals, Name = ShowName, Stats = ShowStats,
            },
            TextColor = PatternColor.TryParse(TextColor, out var tc) ? tc.ToHex() : d.TextColor,
            Shadow = Shadow,
            Curve = CurveChoice.Value,
            Gamma = Gamma is { } g ? (double)g : ScreenLayout.DefaultGamma,
        };
    }

    /// <summary>Puts the saved layout and presets in the inputs (start, settings reset).</summary>
    private void Load()
    {
        var layout = ScreenCanvas.Normalize(Settings.Current.MapBuilder.ScreenCanvas);
        _loading = true;
        try
        {
            LoadPresets();
            ScreenName = layout.Name;
            ProjectorWidth = layout.ProjectorWidth;
            ProjectorHeight = layout.ProjectorHeight;
            OrientationChoice = OrientationChoices.First(c => c.Value == layout.Orientation);
            Columns = layout.Columns;
            Rows = layout.Rows;
            OverlapUnitChoice = OverlapUnitChoices.First(c => c.Value == layout.OverlapUnit);
            OverlapH = DisplayRowViewModel.ToDecimal(layout.OverlapH) ?? 0;
            OverlapV = DisplayRowViewModel.ToDecimal(layout.OverlapV) ?? 0;
            ModeChoice = ModeChoices.First(c => c.Value == layout.Mode);
            TargetWidth = layout.TargetWidth;
            TargetHeight = layout.TargetHeight;
            ScreenWidthM = DisplayRowViewModel.ToDecimal(layout.ScreenWidthM);
            BackgroundChoice = BackgroundChoices.FirstOrDefault(c => c.Value == new ScreenBackgroundOption(layout.Background, layout.Brightness))
                ?? BackgroundChoices.FirstOrDefault(c => c.Value.Background == layout.Background) ?? BackgroundChoices[0];
            SolidColor = layout.SolidColor;
            CellSize = layout.CellSize;
            ShowIds = layout.Overlays.Ids;
            ShowOutlines = layout.Overlays.Outlines;
            ShowCentreLines = layout.Overlays.CentreLines;
            ShowCrosses = layout.Overlays.Crosses;
            ShowGrid = layout.Overlays.Grid;
            ShowCircles = layout.Overlays.Circles;
            ShowDiagonals = layout.Overlays.Diagonals;
            ShowName = layout.Overlays.Name;
            ShowStats = layout.Overlays.Stats;
            TextColor = layout.TextColor;
            Shadow = layout.Shadow;
            CurveChoice = CurveChoices.First(c => c.Value == layout.Curve);
            Gamma = DisplayRowViewModel.ToDecimal(layout.Gamma);
            MatchPreset();
        }
        finally
        {
            _loading = false;
        }

        Rebuild(save: false);
    }

    // ---- Presets ----

    private void LoadPresets()
    {
        Presets.Clear();
        foreach (var p in BuiltInPresets)
        {
            Presets.Add(p);
        }

        foreach (var p in Settings.Current.MapBuilder.ProjectorPresets.Where(p => !BuiltInPresets.Any(b => b.Width == p.Width && b.Height == p.Height)))
        {
            Presets.Add(new ProjectorPresetItem(p.Width, p.Height, true));
        }
    }

    /// <summary>Selects the preset of the projector size typed, or none.</summary>
    private void MatchPreset()
    {
        var w = DisplayRowViewModel.ToInt(ProjectorWidth);
        var h = DisplayRowViewModel.ToInt(ProjectorHeight);
        var match = Presets.FirstOrDefault(p => p.Width == w && p.Height == h);
        if (!Equals(SelectedPreset, match))
        {
            var loading = _loading;
            _loading = true;
            SelectedPreset = match;
            _loading = loading;
        }
    }

    partial void OnSelectedPresetChanged(ProjectorPresetItem? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        _loading = true;
        ProjectorWidth = value.Width;
        ProjectorHeight = value.Height;
        _loading = false;
        Changed();
    }

    /// <summary>Saves the projector size typed as a preset (spec/56 "User presets"), at most 100.</summary>
    [RelayCommand]
    private void SavePreset()
    {
        var w = DisplayRowViewModel.ToInt(ProjectorWidth);
        var h = DisplayRowViewModel.ToInt(ProjectorHeight);
        if (w is < PatternScene.MinSide or > PatternScene.MaxSide || h is < PatternScene.MinSide or > PatternScene.MaxSide)
        {
            Notice.Show($"A preset needs a projector of {PatternScene.MinSide} to {PatternScene.MaxSide} px per side.", NoticeKind.Warning);
            return;
        }

        if (Presets.Any(p => p.Width == w && p.Height == h))
        {
            Notice.Show(string.Create(CultureInfo.InvariantCulture, $"{w}x{h} is already in the list."), NoticeKind.Info);
            return;
        }

        var saved = Settings.Current.MapBuilder.ProjectorPresets;
        if (saved.Count >= MapBuilderSettings.MaxProjectorPresets)
        {
            Notice.Show($"At most {MapBuilderSettings.MaxProjectorPresets} saved presets: remove one first.", NoticeKind.Warning);
            return;
        }

        Settings.Update(s => s with { MapBuilder = s.MapBuilder with { ProjectorPresets = [.. saved, new ProjectorPreset(w, h)] } });
        var item = new ProjectorPresetItem(w, h, true);
        Presets.Add(item);
        _loading = true;
        SelectedPreset = item;
        _loading = false;
        Notice.Show(string.Create(CultureInfo.InvariantCulture, $"Preset {w}x{h} saved."), NoticeKind.Success);
    }

    public bool CanRemovePreset => SelectedPreset is { IsUser: true };

    [RelayCommand(CanExecute = nameof(CanRemovePreset))]
    private void RemovePreset()
    {
        if (SelectedPreset is not { IsUser: true } item)
        {
            return;
        }

        Settings.Update(s => s with
        {
            MapBuilder = s.MapBuilder with { ProjectorPresets = [.. s.MapBuilder.ProjectorPresets.Where(p => p.Width != item.Width || p.Height != item.Height)] },
        });
        _loading = true;
        Presets.Remove(item);
        SelectedPreset = null;
        _loading = false;
        Notice.Show($"Preset {item.Label} removed.", NoticeKind.Info);
    }

    // ---- Colours ----
    [RelayCommand]
    private async Task PickTextColor()
    {
        if (await PickColorAsync(TextColor) is { } color)
        {
            TextColor = color;
        }
    }

    [RelayCommand]
    private async Task PickSolidColor()
    {
        if (await PickColorAsync(SolidColor) is { } color)
        {
            SolidColor = color;
        }
    }

    // ---- Save ----
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveCanvasAs()
    {
        if (!Ready())
        {
            return;
        }

        var canvas = Canvas;
        var glyphs = Services?.Glyphs;
        if (await SaveDialog("Save the screen canvas as", canvas.CanvasFileName) is { } path)
        {
            await ExportFiles([new PatternSaveFile(path, () => PatternPng.Of(canvas.Scene(glyphs)))], askConflicts: false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveProjectors()
    {
        if (!Ready() || await FolderDialog("Save the projector images to") is not { } folder)
        {
            return;
        }

        // One scene for every crop: built once, off the UI thread, by the first file.
        var canvas = Canvas;
        var glyphs = Services?.Glyphs;
        var scene = new Lazy<PatternScene>(() => canvas.Scene(glyphs), LazyThreadSafetyMode.ExecutionAndPublication);
        await ExportFiles([.. canvas.Projectors.Select(p => new PatternSaveFile(Path.Combine(folder, canvas.ProjectorFileName(p.Index)), () => canvas.CropPng(scene.Value, p.Index)))],
            askConflicts: true);
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveMasks()
    {
        if (!Ready() || await FolderDialog("Save the blend masks to") is not { } folder)
        {
            return;
        }

        var canvas = Canvas;
        await ExportFiles([.. canvas.Projectors.Select(p => new PatternSaveFile(Path.Combine(folder, canvas.MaskFileName(p.Index)), () => canvas.MaskPng(p.Index)))],
            askConflicts: true);
    }

    private bool Ready()
    {
        if (Services is not null && Canvas.CanRender)
        {
            return true;
        }

        Notice.Show("Fix the problems shown under the preview first.", NoticeKind.Error);
        return false;
    }

    // ---- Rebuild ----
    partial void OnScreenNameChanged(string value) => Changed();

    partial void OnProjectorWidthChanged(decimal? value) => SizeChanged();

    partial void OnProjectorHeightChanged(decimal? value) => SizeChanged();

    partial void OnOrientationChoiceChanged(Choice<ProjectorOrientation> value) => Changed();

    partial void OnColumnsChanged(decimal? value) => Changed();

    partial void OnRowsChanged(decimal? value) => Changed();

    partial void OnModeChoiceChanged(Choice<ScreenMode> value) => Changed();

    /// <summary>
    /// Switching px and % keeps the overlap: the typed values themselves are converted with the projector side (after the orientation), so a value
    /// on an axis with one projector, the From projectors values while Fit to target is shown, and a value in error are kept too; a pixel value
    /// gets the shortest % that gives the same pixels back.
    /// </summary>
    partial void OnOverlapUnitChoiceChanged(Choice<OverlapUnit> oldValue, Choice<OverlapUnit> newValue)
    {
        if (!_loading && oldValue is not null && oldValue.Value != newValue.Value)
        {
            var c = Canvas;
            _loading = true;
            OverlapH = ConvertOverlap(OverlapH, c.ProjectorWidth, newValue.Value);
            OverlapV = ConvertOverlap(OverlapV, c.ProjectorHeight, newValue.Value);
            _loading = false;
        }

        Changed();
    }

    private static decimal? ConvertOverlap(decimal? value, int side, OverlapUnit to)
    {
        if (value is not { } v)
        {
            return null;
        }

        return to == OverlapUnit.Percent
            ? ScreenLayout.OverlapPercent((int)Math.Round(v, MidpointRounding.AwayFromZero), side)
            : ScreenLayout.OverlapPixels((double)v, side);
    }

    partial void OnOverlapHChanged(decimal? value) => Changed();

    partial void OnOverlapVChanged(decimal? value) => Changed();

    partial void OnTargetWidthChanged(decimal? value) => Changed();

    partial void OnTargetHeightChanged(decimal? value) => Changed();

    partial void OnScreenWidthMChanged(decimal? value) => Changed();

    partial void OnBackgroundChoiceChanged(Choice<ScreenBackgroundOption> value) => Changed();

    partial void OnSolidColorChanged(string value) => Changed();

    partial void OnCellSizeChanged(decimal? value) => Changed();

    partial void OnShowIdsChanged(bool value) => Changed();

    partial void OnShowOutlinesChanged(bool value) => Changed();

    partial void OnShowCentreLinesChanged(bool value) => Changed();

    partial void OnShowCrossesChanged(bool value) => Changed();

    partial void OnShowGridChanged(bool value) => Changed();

    partial void OnShowCirclesChanged(bool value) => Changed();

    partial void OnShowDiagonalsChanged(bool value) => Changed();

    partial void OnShowNameChanged(bool value) => Changed();

    partial void OnShowStatsChanged(bool value) => Changed();

    partial void OnTextColorChanged(string value) => Changed();

    partial void OnShadowChanged(bool value) => Changed();

    partial void OnCurveChoiceChanged(Choice<BlendCurve> value) => Changed();

    partial void OnGammaChanged(decimal? value) => Changed();

    private void SizeChanged()
    {
        if (!_loading)
        {
            MatchPreset();
        }

        Changed();
    }

    private void Changed()
    {
        if (!_loading)
        {
            Rebuild(save: true);
        }
    }

    private void Rebuild(bool save)
    {
        var layout = CurrentLayout();
        var canvas = ScreenCanvas.Build(layout);
        Canvas = canvas;

        Problems.Clear();
        foreach (var p in canvas.Problems)
        {
            Problems.Add(new ProblemItem(p.Message, p.IsError));
        }

        var h = canvas.Horizontal;
        var v = canvas.Vertical;
        OverlapText = string.Create(CultureInfo.InvariantCulture, $"= {h.Overlap} x {v.Overlap} px ({h.OverlapPercent:0.#}% x {v.OverlapPercent:0.#}%)");
        CanvasText = Residual(canvas);

        var glyphs = Services?.Glyphs;
        if (!canvas.CanRender)
        {
            ShowScene(null);
        }
        else if (canvas.Height <= InlineSceneHeight && (!UsesCellShapes(layout) || CellCount(canvas, layout) <= InlineSceneCells))
        {
            ShowScene(canvas.Scene(glyphs));
        }
        else
        {
            BuildSceneInBackground(() => canvas.Scene(glyphs));
        }

        DataText = canvas.CanRender ? canvas.Stats().Text : "";
        RefreshSaveState();
        if (save)
        {
            Settings.Update(s => s with { MapBuilder = s.MapBuilder with { ScreenCanvas = layout } });
        }
    }

    private static bool UsesCellShapes(ScreenLayout layout) => layout.Background is ScreenBackground.ColourTiles or ScreenBackground.Rainbow
        or ScreenBackground.Checker or ScreenBackground.RgbTiles or ScreenBackground.CmyTiles;

    private static long CellCount(ScreenCanvas canvas, ScreenLayout layout) =>
        layout.CellSize <= 0 ? long.MaxValue : (long)((canvas.Width + layout.CellSize - 1) / layout.CellSize) * ((canvas.Height + layout.CellSize - 1) / layout.CellSize);

    private static string Residual(ScreenCanvas canvas)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"Canvas {canvas.Width}x{canvas.Height}");
        if (canvas.Layout.Mode != ScreenMode.FitToTarget)
        {
            return text;
        }

        static string Part(int residual, string axis) => residual == 0 ? ""
            : string.Create(CultureInfo.InvariantCulture, $" - {Math.Abs(residual)} px {(residual > 0 ? "missing" : "in excess")} {axis}");
        var parts = Part(canvas.Horizontal.Residual, "across") + Part(canvas.Vertical.Residual, "down");
        return text + (parts.Length == 0 ? " - exact fit" : parts);
    }
}
