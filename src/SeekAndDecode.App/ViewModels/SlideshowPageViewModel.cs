using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Slideshow;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// The Slideshow Builder page (spec/57, decisions M5e-1 .. M5e-6): a table of items in play order, an Own settings card for the selected
/// row, the Sequence and Output cards, presets, the output folder and name, and Add to queue. Everything is checked in Core (timeline) on
/// every change; the items use the analysis of the Files list; the job goes in the shared Render Queue, whose panel shows under the page.
/// </summary>
public sealed partial class SlideshowPageViewModel : PageViewModel
{
    public const string EmptyQueueText = "No jobs. Add files, set the sequence and the output, press Add to queue, then Start.";
    public const string EmptyTableText = "Drop video, image and audio files here, use Add files..., or \"Add to Slideshow\" on the Files page.";
    public const string ChooseFolderHint = "Choose an output folder";
    public const string FolderNotFound = "Folder not found";

    private readonly SettingsService _settings;
    private readonly Func<Task<IReadOnlyList<string>>> _pickFiles;
    private readonly Func<string?, Task<string?>> _pickFolder;
    private readonly Func<string, bool> _directoryExists;
    private readonly IAppLog _log;
    private readonly Func<string, Task<string?>>? _pickColour;
    private bool _loading;
    private SlideshowTimeline? _timeline;
    private (string Path, bool Exists)? _folderCheck;

    public SlideshowPageViewModel(SettingsService settings, FilesPageViewModel files, Func<Task<IReadOnlyList<string>>> pickFiles,
        Func<string?, Task<string?>> pickFolder, Func<string, bool> directoryExists, IAppLog log, Func<string, Task<string?>>? pickColour = null)
    {
        _pickColour = pickColour;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Queue = files ?? throw new ArgumentNullException(nameof(files));
        _pickFiles = pickFiles ?? throw new ArgumentNullException(nameof(pickFiles));
        _pickFolder = pickFolder ?? throw new ArgumentNullException(nameof(pickFolder));
        _directoryExists = directoryExists ?? throw new ArgumentNullException(nameof(directoryExists));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _loading = true;
        SelectedFill = Fills[0];
        SelectedShape = Shapes[0];
        SelectedFadesTo = FadeTargets[0];
        SelectedCanvas = SlideshowPage.CanvasPresets[1];
        SelectedRate = Rates[2];
        SelectedCodec = Codecs[0];
        SelectedProResProfile = ProResProfiles[3];
        SelectedMp4Quality = Mp4Qualities[0];
        SelectedSampleRate = SampleRates[1];
        SelectedAudioFormat = AudioFormats[0];
        SelectedWavBits = WavBitDepths[0];
        SelectedMp3Rate = Mp3Rates[^1];
        SelectedAacRate = AacRates[2];

        OwnLength = new OwnNumberField("Length", "An image: how long it shows. A video or audio file: a shorter length (it plays from its start).", OwnChanged);
        OwnFadeIn = new OwnNumberField("Fade in", "Seconds from the background (or silence) at its start", OwnChanged);
        OwnFadeOut = new OwnNumberField("Fade out", "Seconds to the background (or silence) at its end", OwnChanged);
        OwnCrossfade = new OwnNumberField("Crossfade after", "Seconds this item and the next one overlap", OwnChanged);
        OwnGap = new OwnNumberField("Gap after", "Seconds of background and silence after this item", OwnChanged);
        OwnShape = new OwnChoiceField("Crossfade shape", "How the picture changes at the crossfade after this item", ToInts(Shapes), OwnChanged);
        OwnFill = new OwnChoiceField("Fill", "How this picture fills the canvas", ToInts(Fills), OwnChanged);
        OwnFadesTo = new OwnChoiceField("Fades to", "With a transparent background: where its fades and the gap after it go", ToInts(FadeTargets), OwnChanged);

        _loading = false;
        Items.CollectionChanged += (_, _) => Refresh();
        Load();
        _settings.Reset += (_, _) => Load();

        // Presets renamed or deleted in Settings > Slideshow
        _settings.Changed += (_, _) =>
        {
            if (!_settings.Current.Slideshow.Presets.SequenceEqual(Presets))
            {
                Presets = [.. _settings.Current.Slideshow.Presets];
            }
        };
        Queue.MediaChanged += (_, _) => UpdateMedia();
        if (Queue.RenderQueue is { } queue)
        {
            queue.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(RenderQueueViewModel.IsAdding))
                {
                    Refresh();
                }
            };
        }
    }

    public override string Title => "Slideshow Builder";

    /// <summary>The Files page: the analysis of the items, the Render Queue and its shared panel (spec/20).</summary>
    public FilesPageViewModel Queue { get; }

    // ---------- Choices ----------

    public static IReadOnlyList<Choice<CanvasFill>> Fills { get; } =
    [
        new(CanvasFill.Fit, "Fit"), new(CanvasFill.PixelPerfect, "Pixel perfect"), new(CanvasFill.Stretch, "Stretch"),
        new(CanvasFill.ClipHorizontal, "Clip horizontal"), new(CanvasFill.ClipVertical, "Clip vertical"),
    ];

    public static IReadOnlyList<Choice<CrossfadeShape>> Shapes { get; } = [new(CrossfadeShape.Dissolve, "Dissolve"), new(CrossfadeShape.DipToBackground, "Dip to background")];

    public static IReadOnlyList<Choice<FadeTarget>> FadeTargets { get; } = [new(FadeTarget.Transparent, "Transparent"), new(FadeTarget.Black, "Black")];

    public static IReadOnlyList<CanvasPreset> CanvasPresets => SlideshowPage.CanvasPresets;

    /// <summary>The frame rate presets and "Custom" (a rate of 0).</summary>
    public static IReadOnlyList<Choice<FrameRate>> Rates { get; } =
        [.. FrameRate.Presets.Select(r => new Choice<FrameRate>(r, r.Label + " fps")), new(new FrameRate(0, 1), "Custom")];

    public static IReadOnlyList<Choice<string>> Codecs { get; } = [.. SlideshowCodecs.All.Select(f => new Choice<string>(f.Id, f.Label))];

    public static IReadOnlyList<Choice<ProResProfile>> ProResProfiles { get; } =
        [.. Enum.GetValues<ProResProfile>().Select(p => new Choice<ProResProfile>(p, ProResFunction.ProfileLabel(p)))];

    public static IReadOnlyList<Choice<Mp4Quality>> Mp4Qualities { get; } = [new(Mp4Quality.Standard, "Standard"), new(Mp4Quality.Low, "Low")];

    public static IReadOnlyList<Choice<int>> SampleRates { get; } = [new(44_100, "44.1 kHz"), new(48_000, "48 kHz"), new(96_000, "96 kHz")];

    public static IReadOnlyList<Choice<SlideshowAudioFormat>> AudioFormats { get; } =
        [new(SlideshowAudioFormat.Wav, "WAV"), new(SlideshowAudioFormat.Mp3, "MP3"), new(SlideshowAudioFormat.Aac, "AAC (.m4a)")];

    public static IReadOnlyList<Choice<int>> WavBitDepths { get; } = [new(16, "16 bit"), new(24, "24 bit")];

    public static IReadOnlyList<Choice<int>> Mp3Rates { get; } = [.. SlideshowSettings.Mp3Rates.Select(r => new Choice<int>(r, $"{r} kbps"))];

    public static IReadOnlyList<Choice<int>> AacRates { get; } = [.. SlideshowSettings.AacRates.Select(r => new Choice<int>(r, $"{r} kbps"))];

    public static decimal MaxSeconds => (decimal)SlideshowSettings.MaxSeconds;

    public static decimal MinCanvas => SlideshowOutput.MinCanvas;

    public static decimal MaxCanvas => SlideshowOutput.MaxCanvas;

    public static decimal MinHapChunks => ConversionOptions.MinHapChunks;

    public static decimal MaxHapChunks => ConversionOptions.MaxHapChunks;

    // ---------- Items ----------

    public ObservableCollection<SlideshowRowViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(OwnTitle))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    public partial SlideshowRowViewModel? SelectedItem { get; set; }

    public bool HasSelection => SelectedItem is not null;

    public bool IsEmpty => Items.Count == 0;

    public string OwnTitle => SelectedItem is { } row ? $"Own settings of {row.Name}" : "Own settings";

    public OwnNumberField OwnLength { get; }

    public OwnNumberField OwnFadeIn { get; }

    public OwnNumberField OwnFadeOut { get; }

    public OwnNumberField OwnCrossfade { get; }

    public OwnNumberField OwnGap { get; }

    public OwnChoiceField OwnShape { get; }

    public OwnChoiceField OwnFill { get; }

    public OwnChoiceField OwnFadesTo { get; }

    // ---------- Sequence ----------

    [ObservableProperty]
    public partial decimal? ImageSeconds { get; set; } = (decimal)SlideshowDefaults.DefaultImageSeconds;

    [ObservableProperty]
    public partial decimal? FadeInSeconds { get; set; } = 0;

    [ObservableProperty]
    public partial decimal? FadeOutSeconds { get; set; } = 0;

    [ObservableProperty]
    public partial decimal? CrossfadeSeconds { get; set; } = 0;

    [ObservableProperty]
    public partial Choice<CrossfadeShape> SelectedShape { get; set; }

    [ObservableProperty]
    public partial decimal? GapSeconds { get; set; } = 0;

    [ObservableProperty]
    public partial Choice<CanvasFill> SelectedFill { get; set; }

    [ObservableProperty]
    public partial Choice<FadeTarget> SelectedFadesTo { get; set; }

    // ---------- Output ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAudio))]
    public partial bool IsVideo { get; set; } = true;

    public bool IsAudio
    {
        get => !IsVideo;
        set => IsVideo = !value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomCanvas))]
    public partial CanvasPreset SelectedCanvas { get; set; }

    public bool IsCustomCanvas => SelectedCanvas.IsCustom;

    [ObservableProperty]
    public partial decimal? CanvasWidth { get; set; } = 1920;

    [ObservableProperty]
    public partial decimal? CanvasHeight { get; set; } = 1080;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomRate))]
    public partial Choice<FrameRate> SelectedRate { get; set; }

    public bool IsCustomRate => SelectedRate.Value.Numerator == 0;

    [ObservableProperty]
    public partial string CustomRateText { get; set; } = "25";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpaque))]
    public partial bool IsTransparent { get; set; }

    public bool IsOpaque => !IsTransparent;

    /// <summary>The background colour as #RRGGBB, chosen with the Windows colour dialog as everywhere in the app (decision M5e-8).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackgroundBrush))]
    public partial string BackgroundColour { get; set; } = "#000000";

    public Avalonia.Media.IBrush BackgroundBrush => Rgb.TryParseHex(BackgroundColour, out var c)
        ? new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(c.R, c.G, c.B))
        : Avalonia.Media.Brushes.Black;

    /// <summary>The codec keeps alpha but the background is a colour: the transparency of the pictures is laid over it (decision M5e-8).</summary>
    [ObservableProperty]
    public partial string? AlphaFlattenWarning { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowHapChunks), nameof(ShowProResProfile), nameof(ShowMp4Quality))]
    public partial Choice<string> SelectedCodec { get; set; }

    public bool ShowHapChunks => SlideshowCodecs.Find(SelectedCodec.Value) is HapFunction;

    public bool ShowProResProfile => SlideshowCodecs.Find(SelectedCodec.Value) is ProResFunction;

    public bool ShowMp4Quality => SlideshowCodecs.Find(SelectedCodec.Value) is Mp4Function;

    [ObservableProperty]
    public partial decimal? HapChunks { get; set; } = 1;

    [ObservableProperty]
    public partial Choice<ProResProfile> SelectedProResProfile { get; set; }

    [ObservableProperty]
    public partial Choice<Mp4Quality> SelectedMp4Quality { get; set; }

    [ObservableProperty]
    public partial bool EmbedAudio { get; set; } = true;

    [ObservableProperty]
    public partial Choice<int> SelectedSampleRate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWav), nameof(IsMp3), nameof(IsAac))]
    public partial Choice<SlideshowAudioFormat> SelectedAudioFormat { get; set; }

    public bool IsWav => SelectedAudioFormat.Value == SlideshowAudioFormat.Wav;

    public bool IsMp3 => SelectedAudioFormat.Value == SlideshowAudioFormat.Mp3;

    public bool IsAac => SelectedAudioFormat.Value == SlideshowAudioFormat.Aac;

    [ObservableProperty]
    public partial Choice<int> SelectedWavBits { get; set; }

    [ObservableProperty]
    public partial Choice<int> SelectedMp3Rate { get; set; }

    [ObservableProperty]
    public partial Choice<int> SelectedAacRate { get; set; }

    [ObservableProperty]
    public partial bool SkipItemsWithoutAudio { get; set; }

    [ObservableProperty]
    public partial string OutputFolder { get; set; } = "";

    [ObservableProperty]
    public partial string FileName { get; set; } = SlideshowPage.DefaultFileName;

    // ---------- Presets ----------

    [ObservableProperty]
    public partial IReadOnlyList<SlideshowPreset> Presets { get; private set; } = [];

    public bool HasPresets => Presets.Count > 0;

    [ObservableProperty]
    public partial string PresetNameText { get; set; } = "";

    [ObservableProperty]
    public partial string? PresetNameError { get; private set; }

    /// <summary>"Replaces the preset with this name" while the typed name is taken.</summary>
    [ObservableProperty]
    public partial string PresetNameHint { get; private set; } = "";

    // ---------- What the page shows ----------

    [ObservableProperty]
    public partial string Extension { get; private set; } = ".mov";

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string OutputNotes { get; private set; } = "";

    [ObservableProperty]
    public partial string? CanvasError { get; private set; }

    [ObservableProperty]
    public partial string? RateError { get; private set; }

    [ObservableProperty]
    public partial string? FolderError { get; private set; }

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    [ObservableProperty]
    public partial bool CanAddToQueue { get; private set; }

    [ObservableProperty]
    public partial string AddTip { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanUseFirstItem { get; private set; }

    /// <summary>The timeline of the last check (tests).</summary>
    public SlideshowTimeline? Timeline => _timeline;

    // ---------- Changes ----------

    partial void OnSelectedItemChanged(SlideshowRowViewModel? value) => LoadOwn();

    partial void OnImageSecondsChanged(decimal? value) => Changed();

    partial void OnFadeInSecondsChanged(decimal? value) => Changed();

    partial void OnFadeOutSecondsChanged(decimal? value) => Changed();

    partial void OnCrossfadeSecondsChanged(decimal? value) => Changed();

    partial void OnSelectedShapeChanged(Choice<CrossfadeShape> value) => Changed();

    partial void OnGapSecondsChanged(decimal? value) => Changed();

    partial void OnSelectedFillChanged(Choice<CanvasFill> value) => Changed();

    partial void OnSelectedFadesToChanged(Choice<FadeTarget> value) => Changed();

    partial void OnIsVideoChanged(bool value) => Changed();

    partial void OnSelectedCanvasChanged(CanvasPreset value)
    {
        if (!value.IsCustom && !_loading)
        {
            _loading = true;
            try
            {
                CanvasWidth = value.Width;
                CanvasHeight = value.Height;
            }
            finally
            {
                _loading = false;
            }
        }

        Changed();
    }

    partial void OnCanvasWidthChanged(decimal? value) => CanvasSizeTyped();

    partial void OnCanvasHeightChanged(decimal? value) => CanvasSizeTyped();

    partial void OnSelectedRateChanged(Choice<FrameRate> value) => Changed();

    partial void OnCustomRateTextChanged(string value) => Changed();

    partial void OnIsTransparentChanged(bool value) => Changed();

    partial void OnSelectedCodecChanged(Choice<string> value) => AlphaCodecChosen();

    partial void OnBackgroundColourChanged(string value) => Changed();

    partial void OnHapChunksChanged(decimal? value) => Changed();

    partial void OnSelectedProResProfileChanged(Choice<ProResProfile> value) => AlphaCodecChosen();

    /// <summary>A codec with alpha chosen by the user turns Transparent on (it can be turned off again; decision M5e-8).</summary>
    private void AlphaCodecChosen()
    {
        if (!_loading && IsVideo && !IsTransparent && SlideshowCodecs.KeepsAlpha(Output()))
        {
            IsTransparent = true;
            return;
        }

        Changed();
    }

    [RelayCommand]
    private async Task PickBackgroundColourAsync()
    {
        if (_pickColour is null)
        {
            return;
        }

        try
        {
            if (await _pickColour(BackgroundColour) is { } colour)
            {
                BackgroundColour = colour;
            }
        }
        catch (Exception ex)
        {
            _log.Error("Slideshow: the colour dialog failed", ex);
        }
    }

    partial void OnSelectedMp4QualityChanged(Choice<Mp4Quality> value) => Changed();

    partial void OnEmbedAudioChanged(bool value) => Changed();

    partial void OnSelectedSampleRateChanged(Choice<int> value) => Changed();

    partial void OnSelectedAudioFormatChanged(Choice<SlideshowAudioFormat> value) => Changed();

    partial void OnSelectedWavBitsChanged(Choice<int> value) => Changed();

    partial void OnSelectedMp3RateChanged(Choice<int> value) => Changed();

    partial void OnSelectedAacRateChanged(Choice<int> value) => Changed();

    partial void OnSkipItemsWithoutAudioChanged(bool value) => Changed();

    partial void OnOutputFolderChanged(string value) => Changed();

    partial void OnFileNameChanged(string value) => Changed(save: false);

    partial void OnPresetNameTextChanged(string value) => CheckPresetName();

    partial void OnPresetsChanged(IReadOnlyList<SlideshowPreset> value)
    {
        OnPropertyChanged(nameof(HasPresets));
        CheckPresetName();
    }

    /// <summary>A typed size selects its preset when it has one, Custom otherwise.</summary>
    private void CanvasSizeTyped()
    {
        if (!_loading && CanvasWidth is { } w && CanvasHeight is { } h)
        {
            var preset = SlideshowPage.PresetOf((int)w, (int)h);
            if (preset != SelectedCanvas && !(preset.IsCustom && SelectedCanvas.IsCustom))
            {
                _loading = true;
                try
                {
                    SelectedCanvas = preset;
                }
                finally
                {
                    _loading = false;
                }
            }
        }

        Changed();
    }

    private void Changed(bool save = true)
    {
        if (_loading)
        {
            return;
        }

        Refresh();
        LoadOwn();
        if (save)
        {
            _settings.Update(s => s with { Slideshow = s.Slideshow with { Sequence = Sequence(), Output = Output(), OutputFolder = OutputFolder } });
        }
    }

    /// <summary>A field of the Own settings card changed: the selected row gets the values.</summary>
    private void OwnChanged()
    {
        if (SelectedItem is not { } row)
        {
            return;
        }

        row.Own = new SlideshowOverrides
        {
            LengthSeconds = OwnLength.Own,
            FadeInSeconds = OwnFadeIn.Own,
            FadeOutSeconds = OwnFadeOut.Own,
            CrossfadeSeconds = OwnCrossfade.Own,
            CrossfadeShape = (CrossfadeShape?)OwnShape.Own,
            GapSeconds = OwnGap.Own,
            Fill = (CanvasFill?)OwnFill.Own,
            FadesTo = (FadeTarget?)OwnFadesTo.Own,
        };
        Refresh();
    }

    private void LoadOwn()
    {
        var own = SelectedItem?.Own ?? new SlideshowOverrides();
        var sequence = Sequence();
        var kind = SelectedItem?.Item.Kind;
        var fileLength = SelectedItem?.Info?.DurationSeconds;
        var lengthText = kind == MediaKind.Image
            ? SlideshowTimelineBuilder.Seconds(sequence.ImageSeconds) + " (Image duration)"
            : fileLength is { } d ? SlideshowTimelineBuilder.Seconds(d) + " (the whole file)" : "the whole file";
        OwnLength.Load(own.LengthSeconds, kind == MediaKind.Image ? sequence.ImageSeconds : fileLength ?? 0, lengthText);
        OwnFadeIn.Load(own.FadeInSeconds, sequence.FadeInSeconds, SlideshowTimelineBuilder.Seconds(sequence.FadeInSeconds));
        OwnFadeOut.Load(own.FadeOutSeconds, sequence.FadeOutSeconds, SlideshowTimelineBuilder.Seconds(sequence.FadeOutSeconds));
        OwnCrossfade.Load(own.CrossfadeSeconds, sequence.CrossfadeSeconds, SlideshowTimelineBuilder.Seconds(sequence.CrossfadeSeconds));
        OwnGap.Load(own.GapSeconds, sequence.GapSeconds, SlideshowTimelineBuilder.Seconds(sequence.GapSeconds));
        OwnShape.Load((int?)own.CrossfadeShape, (int)sequence.CrossfadeShape);
        OwnFill.Load((int?)own.Fill, (int)sequence.Fill);
        OwnFadesTo.Load((int?)own.FadesTo, (int)sequence.FadesTo);
    }

    // ---------- Items ----------

    /// <summary>Adds files at the end (the same file may come several times) and imports into the Files list those it does not have.</summary>
    public int AddPaths(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var clean = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (clean.Count == 0)
        {
            return 0;
        }

        Queue.ImportMissing(clean);
        foreach (var path in clean)
        {
            var media = Queue.MediaOf(path);
            Items.Add(new SlideshowRowViewModel(path, media?.State ?? MediaProbeState.Pending, media?.Info));
        }

        SelectedItem ??= Items[0];
        OnPropertyChanged(nameof(IsEmpty));
        return clean.Count;
    }

    [RelayCommand]
    private async Task AddFilesAsync()
    {
        try
        {
            AddPaths(await _pickFiles());
        }
        catch (Exception ex)
        {
            _log.Warn("The Slideshow file dialog failed", ex);
        }
    }

    [RelayCommand]
    private void Remove(SlideshowRowViewModel? row)
    {
        row ??= SelectedItem;
        if (row is null)
        {
            return;
        }

        var index = Items.IndexOf(row);
        Items.Remove(row);
        if (ReferenceEquals(SelectedItem, row) || SelectedItem is null)
        {
            SelectedItem = Items.Count == 0 ? null : Items[Math.Clamp(index, 0, Items.Count - 1)];
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private void ClearAll()
    {
        Items.Clear();
        SelectedItem = null;
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Moves a row (drag in the table, Alt+Up / Alt+Down); the selection follows it.</summary>
    public void MoveItem(int from, int to)
    {
        if (from < 0 || from >= Items.Count || to < 0 || to >= Items.Count || from == to)
        {
            return;
        }

        var row = Items[from];
        Items.Move(from, to);
        SelectedItem = row;
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private int SelectedIndex => SelectedItem is { } row ? Items.IndexOf(row) : -1;

    private bool CanMoveUp() => SelectedIndex > 0;

    private bool CanMoveDown() => SelectedIndex >= 0 && SelectedIndex < Items.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => MoveItem(SelectedIndex, SelectedIndex - 1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => MoveItem(SelectedIndex, SelectedIndex + 1);

    /// <summary>The Files list analysed or imported files: the rows take what it knows now.</summary>
    public void UpdateMedia()
    {
        var changed = false;
        foreach (var row in Items)
        {
            if (Queue.MediaOf(row.Path) is { } media)
            {
                if (media.State != row.State || !ReferenceEquals(media.Info, row.Info))
                {
                    row.State = media.State;
                    row.Info = media.Info;
                    changed = true;
                }
            }
            else if (row.State == MediaProbeState.Pending && !Queue.IsScanning)
            {
                // The import ended without it: not a file the list takes, or not there
                row.State = MediaProbeState.Failed;
                changed = true;
            }
        }

        if (changed)
        {
            Refresh();
            LoadOwn();
        }
    }

    /// <summary>"Use first item": the canvas takes the size of the first picture, fitted to the codec's size steps.</summary>
    [RelayCommand]
    private void UseFirstItem()
    {
        if (Items.Select(r => r.Item).FirstOrDefault(i => i.Kind is MediaKind.Video or MediaKind.Image && i.Info is { Width: > 0, Height: > 0 }) is not { Info: { } info })
        {
            return;
        }

        var (stepX, stepY) = SlideshowCodecs.SizeStep(Output());
        var (w, h) = SlideshowCodecs.Fit(info.Width!.Value, info.Height!.Value, stepX, stepY);
        _loading = true;
        try
        {
            CanvasWidth = Math.Clamp(w, SlideshowOutput.MinCanvas, SlideshowOutput.MaxCanvas);
            CanvasHeight = Math.Clamp(h, SlideshowOutput.MinCanvas, SlideshowOutput.MaxCanvas);
            SelectedCanvas = SlideshowPage.PresetOf((int)CanvasWidth.Value, (int)CanvasHeight.Value);
        }
        finally
        {
            _loading = false;
        }

        Changed();
    }

    // ---------- Output folder, queue ----------

    [RelayCommand]
    private async Task BrowseFolderAsync()
    {
        try
        {
            var folder = await _pickFolder(string.IsNullOrWhiteSpace(OutputFolder) ? null : OutputFolder);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                OutputFolder = folder;
                RecheckFolder();
            }
        }
        catch (Exception ex)
        {
            _log.Warn("The Slideshow output folder dialog failed", ex);
        }
    }

    [RelayCommand]
    private async Task AddToQueueAsync()
    {
        Refresh();
        if (!CanAddToQueue || Queue.RenderQueue is not { } queue)
        {
            return;
        }

        var items = new EquatableArray<SlideshowItem>(Items.Select(r => r.Item));
        var sequence = Sequence();
        var output = Output();
        var path = Path.Combine(OutputFolder.Trim(), SlideshowPage.FileName(FileName, output));
        var added = await queue.AddJobsAsync([(path, 0)], (_, target, replace) => new SlideshowJob(items, sequence, output, target, replace));
        if (added > 0)
        {
            Queue.IsConversionPanelExpanded = true;
        }

        Refresh();
    }

    // ---------- Presets ----------

    [RelayCommand]
    private void LoadPreset(SlideshowPreset? preset)
    {
        if (preset is null)
        {
            return;
        }

        Apply(preset.Sequence, preset.Output);
        _settings.Update(s => s with { Slideshow = s.Slideshow with { Sequence = Sequence(), Output = Output() } });
    }

    [RelayCommand]
    private void SavePreset()
    {
        CheckPresetName();
        var name = SlideshowSettings.CutName(PresetNameText);
        if (PresetNameError is not null || name.Length == 0)
        {
            return;
        }

        var preset = new SlideshowPreset(name, Sequence(), Output());
        _settings.Update(s =>
        {
            var list = s.Slideshow.Presets.Where(p => !string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Append(preset);
            return s with { Slideshow = s.Slideshow with { Presets = SlideshowSettings.NormalizePresets(list) } };
        });
        Presets = [.. _settings.Current.Slideshow.Presets];
        PresetNameText = "";
    }

    private void CheckPresetName()
    {
        var name = SlideshowSettings.CutName(PresetNameText);
        PresetNameError = name.Length == 0 ? null
            : Presets.Count >= SlideshowSettings.MaxPresets && !Presets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                ? string.Create(CultureInfo.InvariantCulture, $"At most {SlideshowSettings.MaxPresets} presets: delete one in Settings > Slideshow")
                : null;
        PresetNameHint = name.Length > 0 && Presets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            ? "Replaces the preset with this name" : "";
    }

    // ---------- Check ----------

    /// <summary>The sequence defaults of the fields (an empty box counts as 0, the image duration as its default).</summary>
    public SlideshowDefaults Sequence() => new()
    {
        ImageSeconds = (double)(ImageSeconds ?? (decimal)SlideshowDefaults.DefaultImageSeconds),
        FadeInSeconds = (double)(FadeInSeconds ?? 0),
        FadeOutSeconds = (double)(FadeOutSeconds ?? 0),
        CrossfadeSeconds = (double)(CrossfadeSeconds ?? 0),
        CrossfadeShape = SelectedShape.Value,
        GapSeconds = (double)(GapSeconds ?? 0),
        Fill = SelectedFill.Value,
        FadesTo = SelectedFadesTo.Value,
    };

    /// <summary>The output of the fields; a custom rate that is not valid stays at the last valid one (the field says why).</summary>
    public SlideshowOutput Output()
    {
        var rate = IsCustomRate ? FrameRate.TryParse(CustomRateText, out var custom) ? custom : FrameRate.Default : SelectedRate.Value;
        var chunks = (int)Math.Clamp(Math.Round(HapChunks ?? 1), ConversionOptions.MinHapChunks, ConversionOptions.MaxHapChunks);
        return new SlideshowOutput
        {
            Kind = IsVideo ? SlideshowOutputKind.Video : SlideshowOutputKind.Audio,
            Width = (int)Math.Clamp(CanvasWidth ?? 1920, SlideshowOutput.MinCanvas, SlideshowOutput.MaxCanvas),
            Height = (int)Math.Clamp(CanvasHeight ?? 1080, SlideshowOutput.MinCanvas, SlideshowOutput.MaxCanvas),
            Rate = rate,
            Background = IsTransparent ? null : Rgb.TryParseHex(BackgroundColour, out var colour) ? colour : new Rgb(0, 0, 0),
            VideoFunction = SelectedCodec.Value,
            CodecOptions = new ConversionOptions
            {
                HapChunksEnabled = chunks > 1, HapChunkCount = chunks, ProResProfile = SelectedProResProfile.Value, Mp4Quality = SelectedMp4Quality.Value,
            },
            EmbedAudio = EmbedAudio,
            SampleRate = SelectedSampleRate.Value,
            AudioFormat = SelectedAudioFormat.Value,
            WavBits = SelectedWavBits.Value,
            Mp3Kbps = SelectedMp3Rate.Value,
            AacKbps = SelectedAacRate.Value,
            SkipItemsWithoutAudio = SkipItemsWithoutAudio,
        };
    }

    /// <summary>Checks everything again: the timeline in Core, the rows, the fields, the folder, the summary and Add to queue.</summary>
    public void Refresh()
    {
        var output = Output();
        var sequence = Sequence();
        var items = Items.Select(r => r.Item).ToList();
        _timeline = SlideshowTimelineBuilder.Build(items, sequence, output);
        foreach (var entry in _timeline.Entries)
        {
            Items[entry.Index].Show(entry, output.Rate, sequence);
        }

        Extension = output.Extension;
        RateError = IsVideo && IsCustomRate && !FrameRate.TryParse(CustomRateText, out _)
            ? string.Create(CultureInfo.InvariantCulture, $"A rate from {FrameRate.MinCustom} to {FrameRate.MaxCustom} fps: 25, 29.97 or 30000/1001")
            : null;
        CanvasError = IsVideo && (CanvasWidth is null || CanvasHeight is null) ? "Type the width and the height"
            : IsVideo ? SlideshowCodecs.SizeProblem(output) : null;
        NameError = SlideshowPage.ValidateFileName(FileName);
        CheckFolder();
        OutputNotes = string.Join(Environment.NewLine, _timeline.OutputNotes);
        AlphaFlattenWarning = IsVideo && !IsTransparent && SlideshowCodecs.KeepsAlpha(output)
            ? "This codec keeps alpha, but the background is a colour: transparent parts of the pictures are laid over it. Tick Transparent to keep them."
            : null;
        CanUseFirstItem = items.Any(i => i.Kind is MediaKind.Video or MediaKind.Image && i.Info is { Width: > 0, Height: > 0 });

        var size = _timeline.CanExport && OutputSizeEstimate.Bytes(new SlideshowJob(new(items), sequence, output, "x")) is { } bytes
            ? "  ·  about " + OutputSizeEstimate.Size(bytes)
            : "";
        Summary = Items.Count == 0 ? "" : SlideshowPage.Summary(_timeline, output.Rate) + size;
        var outputPath = FolderError is null && NameError is null && OutputFolder.Trim().Length > 0 ? Path.Combine(OutputFolder.Trim(), SlideshowPage.FileName(FileName, output)) : null;
        var pathProblem = outputPath is not null
            ? SlideshowPage.ReplacesAnItem(items.Select(i => i.Path), outputPath) ?? new SlideshowJob(new(items), sequence, output, outputPath).CommandTooLong()
            : null;
        var blocker = CanvasError ?? RateError ?? _timeline.Blocker ?? FolderError ?? NameError ?? pathProblem
            ?? (_folderCheck is null ? "Checking the output folder..." : null)
            ?? (Queue.RenderQueue is null ? "The Render Queue is not available" : null)
            ?? (Queue.RenderQueue?.IsAdding == true ? "Adding..." : null);
        CanAddToQueue = blocker is null;
        AddTip = blocker ?? "Adds a Slideshow job to the Render Queue";
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Asks the disk again about the output folder (page shown, Browse, field left), as on the Timecoder page.</summary>
    public void RecheckFolder()
    {
        _folderCheck = null;
        Refresh();
    }

    private void CheckFolder()
    {
        var folder = OutputFolder.Trim();
        if (folder.Length == 0)
        {
            _folderCheck = (folder, false);
            FolderError = ChooseFolderHint;
            return;
        }

        if (!Path.IsPathFullyQualified(folder))
        {
            _folderCheck = (folder, false);
            FolderError = "Write a full path (C:\\... or \\\\server\\share\\...)";
            return;
        }

        if (_folderCheck is { } done && string.Equals(done.Path, folder, StringComparison.OrdinalIgnoreCase))
        {
            FolderError = done.Exists ? null : FolderNotFound;
            return;
        }

        _folderCheck = null;
        FolderError = null;
        _ = Task.Run(() =>
        {
            try
            {
                return _directoryExists(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (string.Equals(OutputFolder.Trim(), folder, StringComparison.OrdinalIgnoreCase))
            {
                _folderCheck = (folder, t.IsCompletedSuccessfully && t.Result);
                Refresh();
            }
        }), TaskScheduler.Default);
    }

    // ---------- Settings ----------

    private void Load()
    {
        var s = _settings.Current.Slideshow;
        Apply(s.Sequence, s.Output);
        _loading = true;
        try
        {
            OutputFolder = s.OutputFolder;
            Presets = [.. s.Presets];
            _folderCheck = null;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
    }

    /// <summary>Shows saved or preset values in the fields, without saving on every field.</summary>
    private void Apply(SlideshowDefaults sequence, SlideshowOutput output)
    {
        var q = SlideshowSettings.Normalize(sequence);
        var o = SlideshowSettings.Normalize(output);
        _loading = true;
        try
        {
            ImageSeconds = (decimal)q.ImageSeconds;
            FadeInSeconds = (decimal)q.FadeInSeconds;
            FadeOutSeconds = (decimal)q.FadeOutSeconds;
            CrossfadeSeconds = (decimal)q.CrossfadeSeconds;
            SelectedShape = Shapes.First(c => c.Value == q.CrossfadeShape);
            GapSeconds = (decimal)q.GapSeconds;
            SelectedFill = Fills.First(c => c.Value == q.Fill);
            SelectedFadesTo = FadeTargets.First(c => c.Value == q.FadesTo);

            IsVideo = o.Kind == SlideshowOutputKind.Video;
            CanvasWidth = o.Width;
            CanvasHeight = o.Height;
            SelectedCanvas = SlideshowPage.PresetOf(o.Width, o.Height);
            var preset = Rates.FirstOrDefault(r => r.Value == o.Rate);
            SelectedRate = preset ?? Rates[^1];
            CustomRateText = preset is null ? o.Rate.Label : CustomRateText;
            IsTransparent = o.Background is null;
            BackgroundColour = (o.Background ?? new Rgb(0, 0, 0)).ToHex();
            SelectedCodec = Codecs.FirstOrDefault(c => c.Value == o.VideoFunction) ?? Codecs[0];
            HapChunks = o.CodecOptions.RequestedHapChunks;
            SelectedProResProfile = ProResProfiles.First(c => c.Value == o.CodecOptions.ProResProfile);
            SelectedMp4Quality = Mp4Qualities.First(c => c.Value == o.CodecOptions.Mp4Quality);
            EmbedAudio = o.EmbedAudio;
            SelectedSampleRate = SampleRates.FirstOrDefault(c => c.Value == o.SampleRate) ?? SampleRates[1];
            SelectedAudioFormat = AudioFormats.First(c => c.Value == o.AudioFormat);
            SelectedWavBits = WavBitDepths.FirstOrDefault(c => c.Value == o.WavBits) ?? WavBitDepths[0];
            SelectedMp3Rate = Mp3Rates.FirstOrDefault(c => c.Value == o.Mp3Kbps) ?? Mp3Rates[^1];
            SelectedAacRate = AacRates.FirstOrDefault(c => c.Value == o.AacKbps) ?? AacRates[2];
            SkipItemsWithoutAudio = o.SkipItemsWithoutAudio;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
        LoadOwn();
    }

    private static IReadOnlyList<Choice<int>> ToInts<T>(IReadOnlyList<Choice<T>> choices)
        where T : struct, Enum => [.. choices.Select(c => new Choice<int>(Convert.ToInt32(c.Value, CultureInfo.InvariantCulture), c.Label))];
}
