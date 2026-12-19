using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Pixelmap;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// The Display Builder (spec/55, decision M5b-4), laid out like pixl Grid: a toolbar, a table of displays and the live preview of the selected display.
/// The displays sit side by side on a hidden canvas, used only by Save Canvas As. Every change rebuilds the displays in Core and is remembered in settings.
/// </summary>
public sealed partial class DisplayBuilderViewModel : PixelmapToolViewModel
{
    /// <summary>Displays with more tiles than this, or taller than <see cref="InlineSceneHeight"/>, build their scene off the UI thread.</summary>
    public const int InlineSceneTiles = 2000;

    public const int InlineSceneHeight = 2160;

    private readonly Dictionary<string, PatternImage> _logos = new(StringComparer.OrdinalIgnoreCase);
    private bool _loading;

    public DisplayBuilderViewModel(SettingsService settings, IPatternExporter? exporter, PixelmapServices? services, IShellLauncher? shell, IAppLog log)
        : base(settings, exporter, services, shell, log)
    {
        Canvas = LedCanvas.Build(new LedCanvasLayout());
        Load(Settings.Current.MapBuilder.DisplayCanvas);
        Settings.Reset += (_, _) => Load(Settings.Current.MapBuilder.DisplayCanvas);
    }

    protected override string ToolName => "Display Builder";

    public static IReadOnlyList<Choice<TileNumbering>> NumberingChoices { get; } =
    [
        new(TileNumbering.RowCommaColumn, "Row,column"), new(TileNumbering.ColumnCommaRow, "Column,row"), new(TileNumbering.ColumnRow, "C3R2"),
        new(TileNumbering.ColumnLetters, "Column letter"), new(TileNumbering.RowLetters, "Row letter"),
        new(TileNumbering.Sequential, "Sequential"), new(TileNumbering.Serpentine, "Serpentine"),
    ];

    public static IReadOnlyList<Choice<BorderStyle>> BorderStyleChoices { get; } =
        [new(BorderStyle.Alternating, "Alternating"), new(BorderStyle.White, "White"), new(BorderStyle.Color, "One colour")];

    public static IReadOnlyList<Choice<StartCorner>> StartCornerChoices { get; } =
        [new(StartCorner.TopLeft, "Top left"), new(StartCorner.TopRight, "Top right"), new(StartCorner.BottomLeft, "Bottom left"), new(StartCorner.BottomRight, "Bottom right")];

    public static IReadOnlyList<Choice<NumberingDirection>> DirectionChoices { get; } =
        [new(NumberingDirection.Rows, "Along rows"), new(NumberingDirection.Columns, "Along columns")];

    public ObservableCollection<DisplayRowViewModel> Displays { get; } = [];


    /// <summary>The displays as built from the inputs.</summary>
    [ObservableProperty]
    public partial LedCanvas Canvas { get; private set; }


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanSaveDisplay), nameof(PreviewHint))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateDisplayCommand), nameof(DeleteDisplayCommand), nameof(SaveDisplayAsCommand))]
    public partial DisplayRowViewModel? SelectedDisplay { get; set; }

    public bool HasSelection => SelectedDisplay is not null;

    /// <summary>What the empty preview says: nothing selected (a click on the empty part of the table), or a problem to correct.</summary>
    public string PreviewHint => HasSelection ? "Correct the values marked below to see the display." : "Select a display in the table to see it.";

    // ---- Shared settings (toolbar) ----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextBrush))]
    public partial string TextColor { get; set; } = "#DCB422";

    public IBrush TextBrush => Swatch(TextColor);

    [ObservableProperty]
    public partial bool Shadow { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesBorderColor))]
    public partial Choice<BorderStyle> BorderStyleChoice { get; set; } = BorderStyleChoices[0];

    public bool UsesBorderColor => BorderStyleChoice.Value == BorderStyle.Color;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BorderBrush))]
    public partial string BorderColor { get; set; } = "#FFFFFF";

    public IBrush BorderBrush => Swatch(BorderColor);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesStartCorner))]
    public partial Choice<TileNumbering> NumberingChoice { get; set; } = NumberingChoices[0];

    /// <summary>Start corner and direction matter only for sequential and serpentine numbers.</summary>
    public bool UsesStartCorner => NumberingChoice.Value is TileNumbering.Sequential or TileNumbering.Serpentine;

    [ObservableProperty]
    public partial Choice<StartCorner> StartCornerChoice { get; set; } = StartCornerChoices[0];

    [ObservableProperty]
    public partial Choice<NumberingDirection> DirectionChoice { get; set; } = DirectionChoices[0];

    /// <summary>Save Display As needs a selected display (decision M5b-5: off with no selection).</summary>
    public bool CanSaveDisplay => CanExport && HasSelection;

    /// <summary>The data of the selected display: "1260x672 - 15x4 Tiles - 7.5x4 m - 5.95 PP".</summary>
    [ObservableProperty]
    public partial string DataText { get; private set; } = "";

    protected override void OnExportStateChanged()
    {
        OnPropertyChanged(nameof(CanSaveDisplay));
        SaveDisplayAsCommand.NotifyCanExecuteChanged();
        SaveAllDisplaysCommand.NotifyCanExecuteChanged();
        SaveCanvasAsCommand.NotifyCanExecuteChanged();
    }


    /// <summary>The layout the inputs describe now.</summary>
    public LedCanvasLayout CurrentLayout() => new()
    {
        Displays = [.. Displays.Select(d => d.ToLayout())],
        Selected = SelectedDisplay is { } s ? Math.Max(0, Displays.IndexOf(s)) : 0,
        TextColor = PatternColor.TryParse(TextColor, out var tc) ? tc.ToHex() : new LedCanvasLayout().TextColor,
        Shadow = Shadow,
        BorderStyle = BorderStyleChoice.Value,
        BorderColor = PatternColor.TryParse(BorderColor, out var bc) ? bc.ToHex() : "#FFFFFF",
        Numbering = NumberingChoice.Value,
        StartCorner = StartCornerChoice.Value,
        Direction = DirectionChoice.Value,
    };

    /// <summary>Puts the displays in the inputs (start, settings reset) and loads their logos.</summary>
    public void Load(LedCanvasLayout layout)
    {
        layout = LedCanvas.Normalize(layout);
        _loading = true;
        try
        {
            TextColor = layout.TextColor;
            Shadow = layout.Shadow;
            BorderStyleChoice = BorderStyleChoices.First(c => c.Value == layout.BorderStyle);
            BorderColor = layout.BorderColor;
            NumberingChoice = NumberingChoices.First(c => c.Value == layout.Numbering);
            StartCornerChoice = StartCornerChoices.First(c => c.Value == layout.StartCorner);
            DirectionChoice = DirectionChoices.First(c => c.Value == layout.Direction);
            Displays.Clear();
            foreach (var d in layout.Displays)
            {
                Displays.Add(new DisplayRowViewModel(this, d));
            }

            Renumber();
            SelectedDisplay = Displays[Math.Clamp(layout.Selected, 0, Displays.Count - 1)];
        }
        finally
        {
            _loading = false;
        }

        Rebuild(save: false);
        _ = LoadLogosAsync();
    }

    /// <summary>A row changed one of its values.</summary>
    public void RowChanged(DisplayRowViewModel row) => Changed();


    // ---- Displays ----
    [RelayCommand]
    private void AddDisplay()
    {
        if (TooMany())
        {
            return;
        }

        // A new display keeps the tile size of the selected one: walls of a show usually share their panels.
        var template = SelectedDisplay?.ToLayout() ?? new LedDisplayLayout();
        Insert(new LedDisplayLayout
        {
            Name = NextName("Display"),
            TileWidth = template.TileWidth,
            TileHeight = template.TileHeight,
            TileWidthMm = template.TileWidthMm,
            TileHeightMm = template.TileHeightMm,
        });
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DuplicateDisplay()
    {
        if (SelectedDisplay is not { } row || TooMany())
        {
            return;
        }

        var source = row.ToLayout();
        Insert(source with { Name = NextName(string.IsNullOrWhiteSpace(source.Name) ? "Display" : source.Name.Trim()) });
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DeleteDisplay()
    {
        if (SelectedDisplay is not { } row)
        {
            return;
        }

        if (Displays.Count == 1)
        {
            Notice.Show("At least one display stays.", NoticeKind.Warning);
            return;
        }

        Ask($"Delete the display \"{row.DisplayLabel}\"?", () =>
        {
            var index = Displays.IndexOf(row);
            Displays.Remove(row);
            Renumber();
            SelectedDisplay = Displays[Math.Clamp(index, 0, Displays.Count - 1)];
            Rebuild(save: true);
        });
    }

    private bool TooMany()
    {
        if (Displays.Count < LedCanvasLayout.MaxDisplays)
        {
            return false;
        }

        Notice.Show($"At most {LedCanvasLayout.MaxDisplays} displays.", NoticeKind.Warning);
        return true;
    }

    private void Insert(LedDisplayLayout layout)
    {
        var row = new DisplayRowViewModel(this, layout);
        var index = SelectedDisplay is { } s ? Displays.IndexOf(s) + 1 : Displays.Count;
        Displays.Insert(Math.Clamp(index, 0, Displays.Count), row);
        Renumber();
        _loading = true;
        SelectedDisplay = row;
        _loading = false;
        Rebuild(save: true);
    }

    private string NextName(string stem)
    {
        var baseName = System.Text.RegularExpressions.Regex.Replace(stem, @"\s+\d+$", "");
        for (var n = 1; ; n++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"{baseName} {n}");
            if (!Displays.Any(d => string.Equals(d.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            {
                return name;
            }
        }
    }

    private void Renumber()
    {
        for (var i = 0; i < Displays.Count; i++)
        {
            Displays[i].Number = i + 1;
        }
    }

    partial void OnSelectedDisplayChanged(DisplayRowViewModel? oldValue, DisplayRowViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }

        if (!_loading)
        {
            Zoom = FrameZoom.Fit;
        }

        Changed();
    }


    // ---- Colours (the Windows colour dialog, decision M5b-4) ----
    [RelayCommand]
    private async Task PickTextColor()
    {
        if (await PickColorAsync(TextColor) is { } color)
        {
            TextColor = color;
        }
    }

    [RelayCommand]
    private async Task PickBorderColor()
    {
        if (await PickColorAsync(BorderColor) is { } color)
        {
            BorderColor = color;
        }
    }

    public async Task PickSolidColorAsync(DisplayRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (await PickColorAsync(row.SolidColor) is { } color)
        {
            row.SolidColor = color;
        }
    }


    // ---- Logos ----

    /// <summary>
    /// A logo box was ticked: the Windows open dialog asks for an image (decision M5b-4). Cancel, or a file that cannot be read, leaves the box unticked.
    /// </summary>
    public async Task ChooseLogoAsync(DisplayRowViewModel row, LogoKind kind)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (Services is null)
        {
            row.SetLogo(kind, false, null);
            return;
        }

        try
        {
            var what = kind == LogoKind.Corner ? "corner logo" : "centre logo";
            var path = await Services.Dialogs.OpenImageAsync($"Choose the {what} of {row.DisplayLabel}", Settings.Current.MapBuilder.LogoFolder);
            if (string.IsNullOrEmpty(path))
            {
                row.SetLogo(kind, false, null);
                return;
            }

            var image = await Services.Logos.LoadAsync(path, CancellationToken.None);
            if (image is null)
            {
                row.SetLogo(kind, false, null);
                Notice.Show($"{Path.GetFileName(path)} cannot be read as an image, or it is larger than 64 million pixels.", NoticeKind.Error);
                return;
            }

            _logos[path] = image;
            var folder = Path.GetDirectoryName(path);
            Settings.Update(s => s with { MapBuilder = s.MapBuilder with { LogoFolder = folder } });
            row.SetLogo(kind, true, path);
        }
        catch (Exception ex)
        {
            Log.Error("Display Builder: choosing a logo failed.", ex);
            row.SetLogo(kind, false, null);
            Notice.Show("The logo could not be opened: " + ex.Message, NoticeKind.Error);
        }
    }

    /// <summary>Reads the logos the displays use; a logo whose file is missing or unreadable is turned off.</summary>
    private async Task LoadLogosAsync()
    {
        if (Services is null)
        {
            return;
        }

        try
        {
            var wanted = Displays.SelectMany(r => new[] { r.CornerLogoOn ? r.CornerLogoPath : null, r.CenterLogoOn ? r.CenterLogoPath : null })
                .OfType<string>()
                .Where(p => !_logos.ContainsKey(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in wanted)
            {
                if (await Services.Logos.LoadAsync(path, CancellationToken.None) is { } image)
                {
                    _logos[path] = image;
                }
                else
                {
                    missing.Add(path);
                }
            }

            foreach (var row in Displays.ToList())
            {
                if (row.CornerLogoOn && row.CornerLogoPath is { } c && missing.Contains(c))
                {
                    row.SetLogo(LogoKind.Corner, false, null);
                }

                if (row.CenterLogoOn && row.CenterLogoPath is { } m && missing.Contains(m))
                {
                    row.SetLogo(LogoKind.Center, false, null);
                }
            }

            if (missing.Count > 0)
            {
                Notice.Show(missing.Count == 1 ? $"Logo not found, turned off: {missing.First()}" : $"{missing.Count} logos not found, turned off.", NoticeKind.Warning);
            }

            if (wanted.Count > 0)
            {
                Rebuild(save: missing.Count > 0);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Display Builder: loading the logos failed.", ex);
        }
    }

    private LedResources Resources()
    {
        // Logos no display uses any more (replaced or turned off) leave memory: turning one on again opens the file dialog and reads it anyway.
        var used = Displays.SelectMany(r => new[] { r.CornerLogoOn ? r.CornerLogoPath : null, r.CenterLogoOn ? r.CenterLogoPath : null })
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in _logos.Keys.Where(p => !used.Contains(p)).ToList())
        {
            _logos.Remove(path);
        }

        var snapshot = new Dictionary<string, PatternImage>(_logos, StringComparer.OrdinalIgnoreCase);
        return new LedResources(Services?.Glyphs, path => snapshot.GetValueOrDefault(path));
    }

    // ---- Export ----
    [RelayCommand(CanExecute = nameof(CanSaveDisplay))]
    private async Task SaveDisplayAs()
    {
        if (SelectedDisplay is not { } selectedRow)
        {
            return;
        }

        var index = Displays.IndexOf(selectedRow);
        if (Services is null || !Canvas.CanRenderDisplay(index))
        {
            Notice.Show("Fix the problems shown under the preview first.", NoticeKind.Error);
            return;
        }

        var path = await SaveDialog("Save display as", Canvas.Displays[index].DefaultFileName);
        if (path is not null)
        {
            var canvas = Canvas;
            var resources = Resources();
            await ExportFiles([new(path, () => PatternPng.Of(LedCanvas.Build(canvas.Layout with { Selected = index }).Scene(LedSceneKind.Display, resources)))], askConflicts: false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task SaveAllDisplays()
    {
        if (Services is null || !Canvas.Displays.All(d => Canvas.CanRenderDisplay(d.Index)))
        {
            Notice.Show("Fix the problems shown under the preview first.", NoticeKind.Error);
            return;
        }

        if (await FolderDialog("Save all displays to") is not { } folder)
        {
            return;
        }

        // Two displays with the same name and size would get the same file: the second gets a number.
        var canvas = Canvas;
        var resources = Resources();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<PatternSaveFile>();
        foreach (var d in canvas.Displays)
        {
            var name = d.DefaultFileName;
            for (var n = 2; !used.Add(name); n++)
            {
                name = OutputNaming.NumberedName(Path.GetFileNameWithoutExtension(d.DefaultFileName), n, ".png");
            }

            var index = d.Index;
            files.Add(new(Path.Combine(folder, name), () => PatternPng.Of(LedCanvas.Build(canvas.Layout with { Selected = index }).Scene(LedSceneKind.Display, resources))));
        }

        await ExportFiles(files, askConflicts: true);
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task SaveCanvasAs()
    {
        if (Services is null || !Canvas.CanRender)
        {
            Notice.Show("Fix the problems shown under the preview first.", NoticeKind.Error);
            return;
        }

        var path = await SaveDialog("Save canvas as", Canvas.DefaultFileName);
        if (path is not null)
        {
            var canvas = Canvas;
            var resources = Resources();
            await ExportFiles([new(path, () => PatternPng.Of(canvas.Scene(LedSceneKind.Canvas, resources)))], askConflicts: false);
        }
    }

    // ---- Rebuild ----
    partial void OnTextColorChanged(string value) => Changed();

    partial void OnShadowChanged(bool value) => Changed();

    partial void OnBorderStyleChoiceChanged(Choice<BorderStyle> value) => Changed();

    partial void OnBorderColorChanged(string value) => Changed();

    partial void OnNumberingChoiceChanged(Choice<TileNumbering> value) => Changed();

    partial void OnStartCornerChoiceChanged(Choice<StartCorner> value) => Changed();

    partial void OnDirectionChoiceChanged(Choice<NumberingDirection> value) => Changed();

    private void Changed()
    {
        if (!_loading)
        {
            Rebuild(save: true);
        }
    }

    private void Rebuild(bool save)
    {
        if (Displays.Count == 0)
        {
            return;
        }

        var layout = CurrentLayout();
        var canvas = LedCanvas.Build(layout);
        Canvas = canvas;
        var selected = SelectedDisplay is null ? null : canvas.Selected;
        var selectedIndex = selected?.Index ?? -1;

        Problems.Clear();
        foreach (var p in canvas.Problems.Where(p => p.Display < 0 || p.Display == selectedIndex || p.IsError))
        {
            // Core already starts a display's message with its name.
            Problems.Add(new ProblemItem(p.Message, p.IsError));
        }

        for (var i = 0; i < Displays.Count && i < canvas.Displays.Count; i++)
        {
            Displays[i].HasProblem = !canvas.CanRenderDisplay(i);
        }

        var resources = Resources();
        if (selected is null || !canvas.CanRenderDisplay(selected.Index))
        {
            ShowScene(null);
        }
        else if (selected.TileCount <= InlineSceneTiles && selected.Height <= InlineSceneHeight)
        {
            ShowScene(canvas.Scene(LedSceneKind.Display, resources));
        }
        else
        {
            // A large display (many tiles, or text glyphs hundreds of pixels tall) is built off the UI thread; the last picture stays meanwhile.
            BuildSceneInBackground(() => canvas.Scene(LedSceneKind.Display, resources));
        }

        DataText = selected is not null && canvas.CanRenderDisplay(selected.Index) ? selected.Stats().Text : "";
        if (save)
        {
            Settings.Update(st => st with { MapBuilder = st.MapBuilder with { DisplayCanvas = layout } });
        }
    }
}
