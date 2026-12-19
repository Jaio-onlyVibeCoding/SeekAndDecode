using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Slideshow;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>The Cutter page: the Joins and Export cards, the output folder and name, the checks and Add to queue (spec/59, decision M5f-7).</summary>
public sealed partial class CutterPageViewModel
{
    public const string OpenFirst = "Open a video or audio file first";
    public const string FolderNotFound = "Folder not found";

    private readonly SettingsService _settings;
    private readonly Func<string?, Task<string?>> _pickFolder;
    private readonly Func<string, bool> _directoryExists;
    private bool _loading;
    private CutTimeline? _timeline;
    private (string Path, bool Exists)? _folderCheck;
    private ConversionOptions _codecOptions = new();

    // ---------- Choices ----------

    public static IReadOnlyList<Choice<CutJoinKind>> JoinKinds { get; } =
        [new(CutJoinKind.Cut, "Cut"), new(CutJoinKind.Crossfade, "Crossfade"), new(CutJoinKind.FadeOutIn, "Fade out + fade in")];

    public static IReadOnlyList<Choice<string>> Codecs => SlideshowPageViewModel.Codecs;

    public static IReadOnlyList<Choice<ProResProfile>> ProResProfiles => SlideshowPageViewModel.ProResProfiles;

    public static IReadOnlyList<Choice<Mp4Quality>> Mp4Qualities => SlideshowPageViewModel.Mp4Qualities;

    public static IReadOnlyList<Choice<SlideshowAudioFormat>> AudioFormats => SlideshowPageViewModel.AudioFormats;

    public static IReadOnlyList<Choice<int>> WavBitDepths => SlideshowPageViewModel.WavBitDepths;

    public static IReadOnlyList<Choice<int>> Mp3Rates => SlideshowPageViewModel.Mp3Rates;

    public static IReadOnlyList<Choice<int>> AacRates => SlideshowPageViewModel.AacRates;

    public static decimal MaxSeconds => SlideshowPageViewModel.MaxSeconds;

    // ---------- Joins ----------

    [ObservableProperty]
    public partial decimal? FadeInSeconds { get; set; }

    [ObservableProperty]
    public partial decimal? FadeOutSeconds { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCrossfadeJoin), nameof(IsFadeJoin))]
    public partial Choice<CutJoinKind> SelectedJoin { get; set; }

    public bool IsCrossfadeJoin => SelectedJoin.Value == CutJoinKind.Crossfade;

    public bool IsFadeJoin => SelectedJoin.Value == CutJoinKind.FadeOutIn;

    [ObservableProperty]
    public partial decimal? JoinCrossfadeSeconds { get; set; }

    [ObservableProperty]
    public partial decimal? JoinFadeOutSeconds { get; set; }

    [ObservableProperty]
    public partial decimal? JoinFadeInSeconds { get; set; }

    // ---------- Export ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowVideoFormat), nameof(ShowAudioFormat))]
    public partial bool SameAsSource { get; set; } = true;

    public bool ShowVideoFormat => !SameAsSource && !IsAudioOutput;

    public bool ShowAudioFormat => !SameAsSource && IsAudioOutput;

    private bool IsAudioOutput => IsAudio || AudioOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProResProfile), nameof(ShowMp4Quality))]
    public partial Choice<string> SelectedCodec { get; set; }

    public bool ShowProResProfile => SelectedCodec.Value == ProResFunction.ProRes;

    public bool ShowMp4Quality => SelectedCodec.Value is Mp4Function.H264 or Mp4Function.H265;

    [ObservableProperty]
    public partial Choice<ProResProfile> SelectedProResProfile { get; set; }

    [ObservableProperty]
    public partial Choice<Mp4Quality> SelectedMp4Quality { get; set; }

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
    public partial bool EachPart { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowVideoFormat), nameof(ShowAudioFormat))]
    public partial bool AudioOnly { get; set; }

    [ObservableProperty]
    public partial bool AllAudioTracks { get; set; }

    [ObservableProperty]
    public partial bool CanKeepAllTracks { get; private set; }

    /// <summary>The waveform under a video with sound (decision M5f-8).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WantsWaveform))]
    public partial bool ShowVideoWaveform { get; set; }

    // ---------- Output ----------

    [ObservableProperty]
    public partial bool SaveInSourceFolder { get; set; } = true;

    [ObservableProperty]
    public partial string OutputFolder { get; set; } = "";

    [ObservableProperty]
    public partial string Suffix { get; set; } = CutExport.DefaultSuffix;

    [ObservableProperty]
    public partial string FileName { get; set; } = "";

    [ObservableProperty]
    public partial string Extension { get; private set; } = "";

    [ObservableProperty]
    public partial string? FolderError { get; private set; }

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string OutputNotes { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanAddToQueue { get; private set; }

    [ObservableProperty]
    public partial string AddTip { get; private set; } = OpenFirst;

    private void InitExport()
    {
        _loading = true;
        SelectedJoin = JoinKinds[0];
        SelectedCodec = Codecs.FirstOrDefault(c => c.Value == ProResFunction.ProRes) ?? Codecs[0];
        SelectedProResProfile = ProResProfiles.First(c => c.Value == ProResProfile.Hq);
        SelectedMp4Quality = Mp4Qualities[0];
        SelectedAudioFormat = AudioFormats[0];
        SelectedWavBits = WavBitDepths[0];
        SelectedMp3Rate = Mp3Rates[^1];
        SelectedAacRate = AacRates[2];
        _loading = false;
        Load();
        _settings.Reset += (_, _) => Load();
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

    partial void OnFadeInSecondsChanged(decimal? value) => Changed();

    partial void OnFadeOutSecondsChanged(decimal? value) => Changed();

    partial void OnSelectedJoinChanged(Choice<CutJoinKind> value) => Changed();

    partial void OnJoinCrossfadeSecondsChanged(decimal? value) => Changed();

    partial void OnJoinFadeOutSecondsChanged(decimal? value) => Changed();

    partial void OnJoinFadeInSecondsChanged(decimal? value) => Changed();

    partial void OnSameAsSourceChanged(bool value) => Changed();

    partial void OnSelectedCodecChanged(Choice<string> value) => Changed();

    partial void OnSelectedProResProfileChanged(Choice<ProResProfile> value) => Changed();

    partial void OnSelectedMp4QualityChanged(Choice<Mp4Quality> value) => Changed();

    partial void OnSelectedAudioFormatChanged(Choice<SlideshowAudioFormat> value) => Changed();

    partial void OnSelectedWavBitsChanged(Choice<int> value) => Changed();

    partial void OnSelectedMp3RateChanged(Choice<int> value) => Changed();

    partial void OnSelectedAacRateChanged(Choice<int> value) => Changed();

    partial void OnEachPartChanged(bool value) => Changed();

    partial void OnAudioOnlyChanged(bool value) => Changed();

    partial void OnAllAudioTracksChanged(bool value) => Changed();

    partial void OnShowVideoWaveformChanged(bool value)
    {
        Changed();
        StartWaveform();
    }

    partial void OnSaveInSourceFolderChanged(bool value) => Changed();

    partial void OnOutputFolderChanged(string value) => Changed();

    /// <summary>A new suffix proposes the name again (decision M5f-7); the name stays editable.</summary>
    partial void OnSuffixChanged(string value)
    {
        if (!_loading && HasFile)
        {
            FileName = CutterPage.ProposedName(SourcePath, value);
        }

        Changed();
    }

    partial void OnFileNameChanged(string value) => Changed(save: false);

    private void Changed(bool save = true)
    {
        if (_loading)
        {
            return;
        }

        Refresh();
        if (save)
        {
            _settings.Update(s => s with
            {
                Cutter = new CutterSettings
                {
                    Joins = Joins(), Export = Export(), SaveInSourceFolder = SaveInSourceFolder, OutputFolder = OutputFolder ?? "", Suffix = Suffix ?? "",
                    ShowVideoWaveform = ShowVideoWaveform,
                },
            });
        }
    }

    [RelayCommand]
    private async Task BrowseFolderAsync()
    {
        try
        {
            var folder = await _pickFolder(string.IsNullOrWhiteSpace(OutputFolder) ? null : OutputFolder);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                OutputFolder = folder;
                SaveInSourceFolder = false;
                RecheckFolder();
            }
        }
        catch (Exception ex)
        {
            _log.Warn("The Cutter output folder dialog failed", ex);
        }
    }

    // ---------- What the fields say ----------

    /// <summary>The joins of the Joins card; empty boxes count as 0.</summary>
    public CutJoins Joins() => CutterSettings.Normalize(new CutJoins
    {
        FadeInSeconds = (double)(FadeInSeconds ?? 0),
        FadeOutSeconds = (double)(FadeOutSeconds ?? 0),
        Default = new CutJoin(SelectedJoin.Value, (double)(JoinCrossfadeSeconds ?? 0), (double)(JoinFadeOutSeconds ?? 0), (double)(JoinFadeInSeconds ?? 0)),
    });

    /// <summary>The export of the Export card.</summary>
    public CutExport Export() => new()
    {
        EachPart = EachPart,
        AudioOnly = AudioOnly && IsVideo,
        AllAudioTracks = AllAudioTracks,
        SameAsSource = SameAsSource,
        Format = new SlideshowOutput
        {
            VideoFunction = SelectedCodec.Value,
            CodecOptions = _codecOptions with { ProResProfile = SelectedProResProfile.Value, Mp4Quality = SelectedMp4Quality.Value },
            AudioFormat = SelectedAudioFormat.Value,
            WavBits = SelectedWavBits.Value,
            Mp3Kbps = SelectedMp3Rate.Value,
            AacKbps = SelectedAacRate.Value,
        },
    };

    /// <summary>Checks everything again: the timeline in Core, the rows, the folder and name, the summary and Add to queue.</summary>
    public void Refresh()
    {
        RefreshExport();
        RefreshPreview();
    }

    private void RefreshExport()
    {
        if (SourceForJobs is not { } source)
        {
            _timeline = null;
            Summary = "";
            OutputNotes = "";
            CanKeepAllTracks = false;
            Extension = "";
            CanAddToQueue = false;
            AddTip = HasFile ? FileState.Length > 0 ? FileState : WaitingText : OpenFirst;
            OnPropertyChanged(nameof(MarksText));
            OnPropertyChanged(nameof(PositionText));
            return;
        }

        var export = Export();
        var joins = Joins();
        var rate = !CutFormats.IsAudioOutput(source, export) ? (FrameRate?)(source.Rate ?? FrameRate.Default) : null;
        _timeline = CutTimelineBuilder.Build(source, _parts, joins, rate, export.EachPart);
        foreach (var row in Rows)
        {
            var entry = row.Index < _timeline.Entries.Count ? _timeline.Entries[row.Index] : null;
            row.Show(entry, source, hasJoin: !export.EachPart && row.Index < _parts.Count - 1, CutParts.Overlaps(_parts, row.Index));
        }


        CanKeepAllTracks = CutFormats.CanKeepAllTracks(source, export);
        Extension = CutFormats.Extension(source, export);
        NameError = SlideshowPage.ValidateFileName(FileName);
        var folder = CutterPage.Folder(source.Path, SaveInSourceFolder, OutputFolder);
        CheckFolder(folder);
        var paths = folder is not null && FolderError is null && NameError is null
            ? CutterPage.OutputPaths(folder, FileName, Extension, _parts.Count, export.EachPart)
            : [];

        var notes = new List<string>();
        if (source is { Kind: MediaKind.Video, IsVariableFrameRate: true } && !export.AudioOnly)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"Variable frame rate: the result has a constant {source.Rate?.Label ?? "25"} fps (the file's nominal rate)."));
        }

        OutputNotes = string.Join(Environment.NewLine, notes);
        var size = _timeline.CanExport && EstimateBytes(source, export, joins) is { } bytes ? "  ·  about " + OutputSizeEstimate.Size(bytes) : "";
        Summary = _parts.Count == 0 ? "" : CutterPage.Summary(_timeline, source) + size;

        var blocker = _timeline.Blocker
            ?? FolderError ?? NameError
            ?? CutterPage.ReplacesTheSource(source.Path, paths)
            ?? (paths.Count == 0 ? "Choose where the file goes" : null)
            ?? (!SaveInSourceFolder && _folderCheck is null ? "Checking the output folder..." : null)
            ?? (Queue.RenderQueue is null ? "The Render Queue is not available" : null)
            ?? (Queue.RenderQueue?.IsAdding == true ? "Adding..." : null);
        CanAddToQueue = blocker is null;
        AddTip = blocker ?? (export.EachPart && _parts.Count > 1
            ? string.Create(CultureInfo.InvariantCulture, $"Adds {_parts.Count} Cut jobs to the Render Queue, one per part")
            : "Adds a Cut job to the Render Queue");
        OnPropertyChanged(nameof(MarksText));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(ShowVideoFormat));
        OnPropertyChanged(nameof(ShowAudioFormat));
    }

    private long? EstimateBytes(CutSource source, CutExport export, CutJoins joins)
    {
        try
        {
            var job = new CutJob(source, new(_parts), joins, export, "x" + Extension);
            return OutputSizeEstimate.Bytes(job, job.Steps("x", i => "y" + i));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Asks the disk again about the output folder (page shown, Browse, field left), as on the Slideshow page.</summary>
    public void RecheckFolder()
    {
        _folderCheck = null;
        Refresh();
    }

    private void CheckFolder(string? folder)
    {
        if (SaveInSourceFolder)
        {
            FolderError = null;
            return;
        }

        if (folder is null)
        {
            _folderCheck = ("", false);
            FolderError = "Choose an output folder, or tick Source folder";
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
            if (!SaveInSourceFolder && string.Equals(OutputFolder.Trim(), folder, StringComparison.OrdinalIgnoreCase))
            {
                _folderCheck = (folder, t.IsCompletedSuccessfully && t.Result);
                Refresh();
            }
        }), TaskScheduler.Default);
    }

    // ---------- Queue ----------

    [RelayCommand]
    private async Task AddToQueueAsync()
    {
        Refresh();
        if (!CanAddToQueue || Queue.RenderQueue is not { } queue || SourceForJobs is not { } source || _timeline is null)
        {
            return;
        }

        var export = Export();
        var joins = Joins();
        var parts = new EquatableArray<CutPart>(_parts);
        var folder = CutterPage.Folder(source.Path, SaveInSourceFolder, OutputFolder)!;
        var paths = CutterPage.OutputPaths(folder, FileName, Extension, _parts.Count, export.EachPart);
        var items = paths.Select((p, i) => (p, i)).ToList();
        var added = await queue.AddJobsAsync(items, (i, target, replace) =>
            new CutJob(source, parts, joins, export, target, export.EachPart ? i : null, replace));
        if (added > 0)
        {
            Queue.IsConversionPanelExpanded = true;
        }

        Refresh();
    }

    // ---------- Settings ----------

    private void Load()
    {
        var c = _settings.Current.Cutter.Normalized();
        _loading = true;
        try
        {
            FadeInSeconds = (decimal)c.Joins.FadeInSeconds;
            FadeOutSeconds = (decimal)c.Joins.FadeOutSeconds;
            SelectedJoin = JoinKinds.First(j => j.Value == c.Joins.Default.Kind);
            JoinCrossfadeSeconds = (decimal)c.Joins.Default.CrossfadeSeconds;
            JoinFadeOutSeconds = (decimal)c.Joins.Default.FadeOutSeconds;
            JoinFadeInSeconds = (decimal)c.Joins.Default.FadeInSeconds;

            var e = c.Export;
            var f = e.Format;
            EachPart = e.EachPart;
            AudioOnly = e.AudioOnly;
            AllAudioTracks = e.AllAudioTracks;
            SameAsSource = e.SameAsSource;
            _codecOptions = f.CodecOptions;
            SelectedCodec = Codecs.FirstOrDefault(x => x.Value == f.VideoFunction) ?? SelectedCodec;
            SelectedProResProfile = ProResProfiles.First(x => x.Value == f.CodecOptions.ProResProfile);
            SelectedMp4Quality = Mp4Qualities.First(x => x.Value == f.CodecOptions.Mp4Quality);
            SelectedAudioFormat = AudioFormats.First(x => x.Value == f.AudioFormat);
            SelectedWavBits = WavBitDepths.FirstOrDefault(x => x.Value == f.WavBits) ?? WavBitDepths[0];
            SelectedMp3Rate = Mp3Rates.FirstOrDefault(x => x.Value == f.Mp3Kbps) ?? Mp3Rates[^1];
            SelectedAacRate = AacRates.FirstOrDefault(x => x.Value == f.AacKbps) ?? AacRates[2];

            SaveInSourceFolder = c.SaveInSourceFolder;
            OutputFolder = c.OutputFolder;
            Suffix = c.Suffix;
            ShowVideoWaveform = c.ShowVideoWaveform;
            _folderCheck = null;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
    }
}
