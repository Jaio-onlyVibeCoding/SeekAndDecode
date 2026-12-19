using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// The Timecoder page (spec/58, decisions M5d-1 .. M5d-7): SMPTE LTC as Broadcast WAV files. The fields are checked in Core on every change,
/// every invalid field says why, the values are remembered in settings; Add to queue puts one job per file in the shared Render Queue,
/// whose panel (shared with the Files page) shows under the page.
/// </summary>
public sealed partial class TimecoderPageViewModel : PageViewModel
{
    public const string ChooseFolderHint = "Choose an output folder";
    public const string FolderNotFound = "Folder not found";
    public const string EmptyQueueText = "No jobs. Fill in the fields, press Add to queue, then Start.";

    private readonly SettingsService _settings;
    private readonly Func<string?, Task<string?>> _pickFolder;
    private readonly Func<string, bool> _directoryExists;
    private readonly IAppLog _log;
    private bool _loading;
    private bool _settingName;
    private string _proposedName = "";
    private IReadOnlyList<LtcSpan> _spans = [];
    private IReadOnlyList<string> _names = [];

    /// <summary>The folder whose existence was checked last, and the answer (checked off the UI thread: a share may be slow).</summary>
    private (string Path, bool Exists)? _folderCheck;

    public TimecoderPageViewModel(SettingsService settings, FilesPageViewModel files, Func<string?, Task<string?>> pickFolder, Func<string, bool> directoryExists, IAppLog log,
        TimecodeReadViewModel read)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Queue = files ?? throw new ArgumentNullException(nameof(files));
        _pickFolder = pickFolder ?? throw new ArgumentNullException(nameof(pickFolder));
        _directoryExists = directoryExists ?? throw new ArgumentNullException(nameof(directoryExists));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Read = read ?? throw new ArgumentNullException(nameof(read));
        SelectedRate = LtcRateInfo.Of(LtcFrameRate.Fps25);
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

    public override string Title => "Timecoder";

    /// <summary>The Files page holds the Render Queue and the shared panel state (spec/20: shown on Files and Timecoder, same height and show/hide).</summary>
    public FilesPageViewModel Queue { get; }

    /// <summary>The Read tab (spec/58 "Read tab").</summary>
    public TimecodeReadViewModel Read { get; }

    /// <summary>The tool shown: Generate or Read, chosen with the sidebar sub-items and remembered (decision M5d2-4).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGenerate), nameof(IsRead), nameof(ToolDescription))]
    public partial TimecoderTool SelectedTool { get; set; }

    public bool IsGenerate => SelectedTool == TimecoderTool.Generate;

    public bool IsRead => SelectedTool == TimecoderTool.Read;

    /// <summary>The line under the page title: what the tool shown does.</summary>
    public string ToolDescription => IsRead
        ? "Read: which SMPTE linear timecode (LTC) a video or audio file carries, and the timecode at its very first sample."
        : "Generate: SMPTE linear timecode (LTC) written as Broadcast WAV files.";

    partial void OnSelectedToolChanged(TimecoderTool value)
    {
        if (!_loading && _settings.Current.Timecoder.LastTool != value)
        {
            _settings.Update(s => s with { Timecoder = s.Timecoder with { LastTool = value } });
        }
    }

    public static IReadOnlyList<LtcRateInfo> FrameRates => LtcRateInfo.Rates;

    public static IReadOnlyList<Choice<int>> SampleRates { get; } = [new(44100, "44.1 kHz"), new(48000, "48 kHz"), new(96000, "96 kHz")];

    public static IReadOnlyList<Choice<int>> BitDepths { get; } = [new(16, "16 bit"), new(24, "24 bit")];

    public static IReadOnlyList<Choice<int>> ChannelChoices { get; } = [new(1, "Mono"), new(2, "Stereo")];

    public static decimal MinLevel => TimecoderSettings.MinLevelDbfs;

    public static decimal MaxLevel => TimecoderSettings.MaxLevelDbfs;

    public static decimal MaxBatchFiles => LtcBatch.MaxFiles;

    // ---------- Fields ----------

    [ObservableProperty]
    public partial LtcRateInfo SelectedRate { get; set; }

    [ObservableProperty]
    public partial string StartText { get; set; } = TimecoderSettings.DefaultStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDurationMode))]
    public partial bool IsEndMode { get; set; }

    public bool IsDurationMode
    {
        get => !IsEndMode;
        set => IsEndMode = !value;
    }

    [ObservableProperty]
    public partial string DurationText { get; set; } = TimecoderSettings.DefaultDuration;

    [ObservableProperty]
    public partial string EndText { get; set; } = TimecoderSettings.DefaultEnd;

    [ObservableProperty]
    public partial string OutputFolder { get; set; } = "";

    [ObservableProperty]
    public partial string FileName { get; set; } = "";

    /// <summary>The name was typed by hand: it is no longer replaced by the proposal (spec/58).</summary>
    [ObservableProperty]
    public partial bool IsNameEdited { get; private set; }

    [ObservableProperty]
    public partial bool IsBatchOpen { get; set; }

    [ObservableProperty]
    public partial decimal? BatchFiles { get; set; } = 1;

    [ObservableProperty]
    public partial string BatchOffsetText { get; set; } = TimecoderSettings.DefaultBatchOffset;

    /// <summary>The Advanced expander: closed at every start (spec/58), not remembered.</summary>
    [ObservableProperty]
    public partial bool IsAdvancedOpen { get; set; }

    [ObservableProperty]
    public partial Choice<int> SelectedSampleRate { get; set; } = SampleRates[1];

    [ObservableProperty]
    public partial Choice<int> SelectedBitDepth { get; set; } = BitDepths[1];

    [ObservableProperty]
    public partial Choice<int> SelectedChannels { get; set; } = ChannelChoices[0];

    [ObservableProperty]
    public partial decimal? Level { get; set; } = TimecoderSettings.DefaultLevelDbfs;

    [ObservableProperty]
    public partial string UserBitsText { get; set; } = TimecoderSettings.DefaultUserBits;

    // ---------- What the page shows ----------

    [ObservableProperty]
    public partial string? StartError { get; private set; }

    [ObservableProperty]
    public partial string? LengthError { get; private set; }

    /// <summary>The computed value of the field that is not typed (spec/58: shown read-only).</summary>
    [ObservableProperty]
    public partial string ComputedDuration { get; private set; } = "";

    [ObservableProperty]
    public partial string ComputedEnd { get; private set; } = "";

    [ObservableProperty]
    public partial string? FolderError { get; private set; }

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    /// <summary>"and 9 more" under the name in a batch.</summary>
    [ObservableProperty]
    public partial string MoreFilesText { get; private set; } = "";

    [ObservableProperty]
    public partial string? BatchFilesError { get; private set; }

    [ObservableProperty]
    public partial string? BatchOffsetError { get; private set; }

    [ObservableProperty]
    public partial string? BatchWarning { get; private set; }

    /// <summary>"Batch: 10 files, every 01:00:00:00" on the expander title while it makes more than one file.</summary>
    [ObservableProperty]
    public partial string BatchTitle { get; private set; } = "Batch";

    [ObservableProperty]
    public partial string? UserBitsError { get; private set; }

    [ObservableProperty]
    public partial string? LevelError { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanAddToQueue { get; private set; }

    /// <summary>Why Add to queue is off, or what it adds.</summary>
    [ObservableProperty]
    public partial string AddTip { get; private set; } = "";

    [ObservableProperty]
    public partial string AddText { get; private set; } = "Add to queue";

    /// <summary>The number of files Add to queue makes (the batch counts only while its expander is open, decision M5d-7).</summary>
    public int FileCount => _spans.Count;

    /// <summary>The names the files will get, in order.</summary>
    public IReadOnlyList<string> PlannedNames => _names;

    // ---------- Changes ----------

    partial void OnSelectedRateChanged(LtcRateInfo value) => Changed();

    partial void OnStartTextChanged(string value) => Changed();

    partial void OnIsEndModeChanged(bool value)
    {
        // The field that becomes typed starts from the value that was shown, so the length stays the same.
        if (!_loading)
        {
            if (value && ComputedEnd.Length > 0)
            {
                EndText = ComputedEnd;
            }
            else if (!value && ComputedDuration.Length > 0)
            {
                DurationText = ComputedDuration;
            }
        }

        Changed();
    }

    partial void OnDurationTextChanged(string value) => Changed();

    partial void OnEndTextChanged(string value) => Changed();

    partial void OnOutputFolderChanged(string value) => Changed();

    partial void OnFileNameChanged(string value)
    {
        if (!_settingName && !_loading)
        {
            IsNameEdited = !string.Equals(value, _proposedName, StringComparison.Ordinal);
        }

        Changed(save: false);
    }

    partial void OnIsBatchOpenChanged(bool value) => Changed();

    partial void OnBatchFilesChanged(decimal? value) => Changed();

    partial void OnBatchOffsetTextChanged(string value) => Changed();

    partial void OnSelectedSampleRateChanged(Choice<int> value) => Changed();

    partial void OnSelectedBitDepthChanged(Choice<int> value) => Changed();

    partial void OnSelectedChannelsChanged(Choice<int> value) => Changed();

    partial void OnLevelChanged(decimal? value) => Changed();

    partial void OnUserBitsTextChanged(string value) => Changed();

    private void Changed(bool save = true)
    {
        if (_loading)
        {
            return;
        }

        Refresh();
        if (save)
        {
            _settings.Update(s => s with { Timecoder = Snapshot() });
        }
    }

    /// <summary>A timecode field left: valid digits become the full form ("1000000" -> "01:00:00:00", spec/58).</summary>
    public void TidyTimecodeFields()
    {
        var rate = SelectedRate;
        StartText = Tidy(StartText, TimecodeParser.ParseTimecode(StartText, rate));
        DurationText = Tidy(DurationText, TimecodeParser.ParseDuration(DurationText, rate));
        EndText = Tidy(EndText, TimecodeParser.ParseTimecode(EndText, rate));
        BatchOffsetText = Tidy(BatchOffsetText, TimecodeParser.ParseDuration(BatchOffsetText, rate));

        string Tidy(string text, TimecodeParse parse) => parse.IsValid ? parse.Value.Format(rate) : text;
    }

    [RelayCommand]
    private void ResetName()
    {
        IsNameEdited = false;
        SetName(_proposedName);
        Refresh();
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
                RecheckFolder();
            }
        }
        catch (Exception ex)
        {
            _log.Warn("The Timecoder output folder dialog failed", ex);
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

        var folder = OutputFolder.Trim();
        var format = new WaveFormat(SelectedSampleRate.Value, SelectedBitDepth.Value, SelectedChannels.Value);
        var level = (int)(Level ?? TimecoderSettings.DefaultLevelDbfs);
        var userBits = TimecoderSettings.ParseUserBits(UserBitsText).Value;
        var rate = SelectedRate.Rate;
        var items = _spans.Select((span, i) => (Path.Combine(folder, _names[i]), span)).ToList();
        var added = await queue.AddJobsAsync(items, (span, path, replace) =>
            new TimecodeJob(rate, span.StartFrame, span.FrameCount, format, level, userBits, path, replace));
        if (added > 0)
        {
            // The job is in the queue: show the panel (spec/58), shared with the Files page.
            Queue.IsConversionPanelExpanded = true;
        }

        Refresh();
    }

    /// <summary>Checks everything again: the span and the batch in Core, the names, the folder, the advanced values, the summary.</summary>
    public void Refresh()
    {
        var rate = SelectedRate;
        var resolved = LtcSpans.Resolve(rate.Rate, StartText, IsEndMode ? LtcLengthMode.End : LtcLengthMode.Duration, DurationText, EndText);
        StartError = resolved.StartError;
        LengthError = resolved.LengthError;
        ComputedDuration = resolved.Span?.Duration.Format(rate) ?? "";
        ComputedEnd = resolved.Span?.End.Format(rate) ?? "";

        var files = BatchFiles is { } count ? (int)Math.Round(count) : 0;
        LtcBatchResult? batch = null;
        BatchFilesError = null;
        BatchOffsetError = null;
        BatchWarning = null;
        if (resolved.Span is { } first)
        {
            batch = LtcBatch.Plan(first, IsBatchOpen ? files : 1, BatchOffsetText);
            BatchFilesError = batch.CountError;
            BatchOffsetError = batch.OffsetError;
            BatchWarning = batch.Warning;
        }

        _spans = batch?.Spans ?? [];
        BatchTitle = IsBatchOpen && files > 1 && batch?.IsValid == true
            ? string.Create(CultureInfo.InvariantCulture, $"Batch: {files} files, every {TimecodeParser.ParseDuration(BatchOffsetText, rate).Value.Format(rate)}")
            : "Batch";

        // The proposal follows the first file while the name was not typed by hand (spec/58).
        if (resolved.Span is { } span)
        {
            _proposedName = LtcFileName.Propose(span);
            if (!IsNameEdited)
            {
                SetName(_proposedName);
            }
        }

        NameError = LtcFileName.Validate(FileName);
        _names = _spans.Count > 0 && NameError is null ? LtcBatch.Names(_spans, FileName, IsNameEdited) : [];
        if (_names.Count > 0 && !IsNameEdited && _names[0] != FileName)
        {
            SetName(_names[0]);
        }

        MoreFilesText = _names.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $"and {_names.Count - 1} more{(IsNameEdited ? $": {_names[0]} ... {_names[^1]}" : "")}") : "";

        CheckFolder();
        UserBitsError = TimecoderSettings.ParseUserBits(UserBitsText).Error;
        LevelError = Level is { } l && l == Math.Round(l) && l >= MinLevel && l <= MaxLevel
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"A whole number from {MinLevel} to {MaxLevel} dBFS");

        Summary = _spans.Count == 0 ? "" : SummaryText(rate);
        var blocker = StartError ?? LengthError ?? BatchFilesError ?? BatchOffsetError ?? FolderError ?? NameError ?? LevelError ?? UserBitsError
            ?? (_folderCheck is null ? "Checking the output folder..." : null)
            ?? (Queue.RenderQueue is null ? "The Render Queue is not available" : null)
            ?? (Queue.RenderQueue?.IsAdding == true ? "Adding..." : null);
        CanAddToQueue = blocker is null && _spans.Count > 0;
        AddText = _spans.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $"Add {_spans.Count} to queue") : "Add to queue";
        AddTip = blocker ?? (_spans.Count > 1 ? $"Adds {_spans.Count} Timecode jobs to the Render Queue" : "Adds a Timecode job to the Render Queue");
        OnPropertyChanged(nameof(FileCount));
        OnPropertyChanged(nameof(PlannedNames));
    }

    private string SummaryText(LtcRateInfo rate)
    {
        var first = _spans[0];
        var format = new WaveFormat(SelectedSampleRate.Value, SelectedBitDepth.Value, SelectedChannels.Value);
        long Bytes(LtcSpan s) => BroadcastWaveLayout.For(format, rate.SampleAt(s.FrameCount, format.SampleRate)).TotalBytes;
        var frames = first.FrameCount.ToString("N0", CultureInfo.InvariantCulture);
        if (_spans.Count == 1)
        {
            return $"Duration {first.Duration.Format(rate)}  ·  End {first.End.Format(rate)}  ·  {frames} frames  ·  about {OutputSizeEstimate.Size(Bytes(first))}";
        }

        var last = _spans[^1];
        return $"{_spans.Count} files of {first.Duration.Format(rate)} ({frames} frames)  ·  last {last.Start.Format(rate)} to {last.End.Format(rate)}"
            + $"  ·  about {OutputSizeEstimate.Size(Bytes(first) * _spans.Count)} in all";
    }

    /// <summary>
    /// Asks the disk again about the output folder (page shown, Browse, field left): a "Folder not found" answer must clear when a share comes
    /// back or the folder is created, even if the text did not change.
    /// </summary>
    public void RecheckFolder()
    {
        _folderCheck = null;
        Refresh();
    }

    /// <summary>No folder: the hint; a typed folder is checked off the UI thread and flagged when it is not there (decision M5d-6).</summary>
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

    private void SetName(string name)
    {
        _settingName = true;
        try
        {
            FileName = name;
        }
        finally
        {
            _settingName = false;
        }
    }

    private TimecoderSettings Snapshot() => _settings.Current.Timecoder with
    {
        FrameRate = SelectedRate.Rate,
        Start = StartText,
        LengthMode = IsEndMode ? LtcLengthMode.End : LtcLengthMode.Duration,
        Duration = DurationText,
        End = EndText,
        OutputFolder = OutputFolder,
        SampleRate = SelectedSampleRate.Value,
        BitDepth = SelectedBitDepth.Value,
        Channels = SelectedChannels.Value,
        LevelDbfs = Level is { } l ? (int)Math.Clamp(Math.Round(l), MinLevel, MaxLevel) : TimecoderSettings.DefaultLevelDbfs,
        UserBits = UserBitsText,
        BatchOpen = IsBatchOpen,
        BatchFiles = BatchFiles is { } f ? (int)Math.Clamp(Math.Round(f), 1, LtcBatch.MaxFiles) : 1,
        BatchOffset = BatchOffsetText,
    };

    private void Load()
    {
        var s = _settings.Current.Timecoder;
        _loading = true;
        try
        {
            SelectedTool = s.LastTool;
            SelectedRate = LtcRateInfo.Of(s.FrameRate);
            StartText = s.Start;
            IsEndMode = s.LengthMode == LtcLengthMode.End;
            DurationText = s.Duration;
            EndText = s.End;
            OutputFolder = s.OutputFolder;
            SelectedSampleRate = SampleRates.FirstOrDefault(c => c.Value == s.SampleRate) ?? SampleRates[1];
            SelectedBitDepth = BitDepths.FirstOrDefault(c => c.Value == s.BitDepth) ?? BitDepths[1];
            SelectedChannels = ChannelChoices.FirstOrDefault(c => c.Value == s.Channels) ?? ChannelChoices[0];
            Level = s.LevelDbfs;
            UserBitsText = s.UserBits;
            IsBatchOpen = s.BatchOpen;
            BatchFiles = s.BatchFiles;
            BatchOffsetText = s.BatchOffset;
            IsNameEdited = false;
            _folderCheck = null;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
    }
}
