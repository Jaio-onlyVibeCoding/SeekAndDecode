using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Conversion;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>A conversion target in a selector.</summary>
public sealed record FunctionChoice(string Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A labelled value for a selector (profile, quality, audio tracks).</summary>
public sealed record OptionChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One line of the panel's file list: the file, and a warning with the reason when it cannot be converted with these choices.</summary>
public sealed record PlannedItemViewModel(string Path, string SourceName, bool IsProblem, string ToolTip);

/// <summary>
/// The Render Queue panel (spec/20, spec/60): the files loaded with Convert and their options on the left, the shared queue on the right.
/// Reads the queue state on a 100 ms timer (at most 10 updates per second, spec/70). Settings are saved as they change.
/// </summary>
#pragma warning disable CA1001 // Lives as long as the app, like the page that owns it.
public sealed partial class RenderQueueViewModel : ObservableObject
#pragma warning restore CA1001
{
    public const string NoFilesText = "Press Convert on a file, or on the toolbar for the checked files.";
    public const string StartTip = "Start";
    public const string PauseTip = "Pause";
    public const string LockedTip = "Started or finished: it cannot be moved or removed.";

    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(100);

    private readonly RenderQueueService _service;
    private readonly SettingsService _settings;
    private readonly IAppLog _log;
    private readonly Func<string?, Task<string?>> _pickFolder;
    private readonly Func<string, bool> _fileExists;
    private readonly DispatcherTimer? _timer;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _existsCache = new(Core.Paths.PathKey.Comparer);
    private readonly HashSet<string> _uncheckedPaths = new(Core.Paths.PathKey.Comparer);
    private bool _checking;
    private List<PanelFile> _files = [];
    private IReadOnlyList<PlannedOutput> _plan = [];
    private Func<string, PanelFile?>? _resolveFile;
    private long _shownVersion = -1;
    private ConversionSettings _conversion;
    private bool _loading;
    private TaskCompletionSource<(ConflictChoice Choice, bool ApplyToAll)>? _conflict;
    private int _ticks;

    public RenderQueueViewModel(RenderQueueService service, SettingsService settings, IAppLog log, Func<string?, Task<string?>> pickFolder, Func<string, bool> fileExists, bool startTimer = true)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _pickFolder = pickFolder ?? throw new ArgumentNullException(nameof(pickFolder));
        _fileExists = fileExists ?? throw new ArgumentNullException(nameof(fileExists));
        _conversion = settings.Current.Conversion.Normalized();
        // One job at a time (decision M5-9): ffmpeg already uses every core.
        _service.ParallelJobs = 1;
        _service.JobEnded += (entry, result) => Post(() => JobEnded?.Invoke(entry, result));
        _service.QueueEnded += outcome => Post(() => QueueEnded?.Invoke(outcome));
        ApplySettingsToFields();
        // Reset to defaults or File > Import settings (spec/10): the panel shows the new values at once
        _settings.Reset += (_, _) =>
        {
            _conversion = _settings.Current.Conversion.Normalized();
            ApplySettingsToFields();
            Replan();
        };
        if (startTimer)
        {
            _timer = new DispatcherTimer(TickInterval, DispatcherPriority.Background, (_, _) => Tick());
            _timer.Start();
        }
    }

    /// <summary>A job ended, on the UI thread: the page adds the converted file under its source (spec/30).</summary>
    public event Action<QueueEntry, JobRunResult>? JobEnded;

    /// <summary>The queue became idle, on the UI thread: the completion sound.</summary>
    public event Action<QueueOutcome>? QueueEnded;

    /// <summary>The sources of the jobs waiting or running changed: the page lights their Convert icons.</summary>
    public event Action<IReadOnlySet<string>>? SourcesInQueueChanged;

    public RenderQueueService Service => _service;

    // ---------- Files and targets ----------

    public ObservableCollection<PlannedItemViewModel> Planned { get; } = [];

    [ObservableProperty]
    public partial string FilesSummary { get; private set; } = ConversionPlanner.FilesSummary([]);

    [ObservableProperty]
    public partial bool HasFiles { get; private set; }

    [ObservableProperty]
    public partial bool HasVideoFiles { get; private set; }

    [ObservableProperty]
    public partial bool HasImageFiles { get; private set; }

    [ObservableProperty]
    public partial bool HasAudioFiles { get; private set; }

    public IReadOnlyList<FunctionChoice> VideoTargets { get; } = Targets(MediaKind.Video);

    public IReadOnlyList<FunctionChoice> ImageTargets { get; } = Targets(MediaKind.Image);

    public IReadOnlyList<FunctionChoice> AudioTargets { get; } = Targets(MediaKind.Audio);

    [ObservableProperty]
    public partial FunctionChoice? VideoTarget { get; set; }

    [ObservableProperty]
    public partial FunctionChoice? ImageTarget { get; set; }

    [ObservableProperty]
    public partial FunctionChoice? AudioTarget { get; set; }

    [ObservableProperty]
    public partial string QueueableText { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanAddToQueue { get; private set; }

    [ObservableProperty]
    public partial string AddToQueueTip { get; private set; } = NoFilesText;

    // ---------- Options ----------

    [ObservableProperty]
    public partial bool ShowHapOptions { get; private set; }

    [ObservableProperty]
    public partial bool ShowMp4Options { get; private set; }

    [ObservableProperty]
    public partial bool ShowProResOptions { get; private set; }

    [ObservableProperty]
    public partial bool ShowImageToVideo { get; private set; }

    /// <summary>A video file goes to a video target: its frame rate can change (decision R2-8).</summary>
    [ObservableProperty]
    public partial bool ShowVideoFrameRate { get; private set; }

    public const string SameFrameRateText = "Same as source";

    public IReadOnlyList<string> VideoFrameRateChoices { get; } = [SameFrameRateText, .. FrameRate.Presets.Select(p => p.Label)];

    /// <summary>"Same as source", a preset or a custom rate typed in the box.</summary>
    [ObservableProperty]
    public partial string VideoFrameRate { get; set; } = SameFrameRateText;

    [ObservableProperty]
    public partial string? VideoFrameRateError { get; private set; }

    [ObservableProperty]
    public partial bool ShowVideoAudioTracks { get; private set; }

    [ObservableProperty]
    public partial bool ShowWavAudioTracks { get; private set; }

    [ObservableProperty]
    public partial string AlphaNote { get; private set; } = "";

    [ObservableProperty]
    public partial bool HapChunksEnabled { get; set; }

    [ObservableProperty]
    public partial decimal? HapChunkCount { get; set; } = ConversionOptions.DefaultHapChunks;

    public IReadOnlyList<OptionChoice<Mp4Quality>> Mp4Qualities { get; } = [new(Mp4Quality.Standard, "Standard"), new(Mp4Quality.Low, "Low")];

    [ObservableProperty]
    public partial OptionChoice<Mp4Quality>? SelectedMp4Quality { get; set; }

    public IReadOnlyList<OptionChoice<ProResProfile>> ProResProfiles { get; } =
        [.. Enum.GetValues<ProResProfile>().Select(p => new OptionChoice<ProResProfile>(p, ProResFunction.ProfileLabel(p)))];

    [ObservableProperty]
    public partial OptionChoice<ProResProfile>? SelectedProResProfile { get; set; }

    [ObservableProperty]
    public partial decimal? ImageDuration { get; set; } = 1;

    public IReadOnlyList<string> FrameRatePresets { get; } = [.. FrameRate.Presets.Select(p => p.Label)];

    /// <summary>A preset or a custom rate typed in the box.</summary>
    [ObservableProperty]
    public partial string ImageFrameRate { get; set; } = "25";

    [ObservableProperty]
    public partial string? ImageFrameRateError { get; private set; }

    [ObservableProperty]
    public partial string ImageFrameText { get; private set; } = "";

    public IReadOnlyList<OptionChoice<VideoAudioTracks>> VideoAudioChoices { get; } = [new(VideoAudioTracks.First, "First track"), new(VideoAudioTracks.All, "All tracks")];

    [ObservableProperty]
    public partial OptionChoice<VideoAudioTracks>? SelectedVideoAudioTracks { get; set; }

    public IReadOnlyList<OptionChoice<WavAudioTracks>> WavAudioChoices { get; } =
        [new(WavAudioTracks.First, "First track"), new(WavAudioTracks.AllInOne, "All tracks in one WAV"), new(WavAudioTracks.OnePerTrack, "One WAV per track")];

    [ObservableProperty]
    public partial OptionChoice<WavAudioTracks>? SelectedWavAudioTracks { get; set; }

    public static string HapTip => HapFunction.EightBitTip;

    // HAP chunks (decision M5-12): the real limits of the ffmpeg hap encoder, the default shown when off, a short tooltip pointing to the Guide.
    public static decimal MinHapChunks => ConversionOptions.MinHapChunks;

    public static decimal MaxHapChunks => ConversionOptions.MaxHapChunks;

    public const string HapChunksOffText = "Default: 1 chunk";

    public static string HapChunksLimitText => $"Limit: {ConversionOptions.MinHapChunks}-{ConversionOptions.MaxHapChunks}";

    public static string HapChunksTip =>
        "Chunks split each HAP frame into parts that a player can decompress at the same time on several CPU cores, so large videos play more smoothly. "
        + $"Off: 1 chunk. On: {ConversionOptions.DefaultHapChunks} to start, from {ConversionOptions.MinHapChunks} to {ConversionOptions.MaxHapChunks}; "
        + "ffmpeg may use fewer so that they divide the picture evenly. See Guide > Convert files > HAP chunks."
        + Environment.NewLine + HapTip;

    // ---------- Output ----------

    [ObservableProperty]
    public partial bool SaveInSourceFolder { get; set; } = true;

    [ObservableProperty]
    public partial string OutputFolder { get; set; } = "";

    [ObservableProperty]
    public partial string Suffix { get; set; } = "";

    // ---------- Conflict question ----------

    [ObservableProperty]
    public partial bool IsConflictVisible { get; private set; }

    [ObservableProperty]
    public partial string ConflictText { get; private set; } = "";

    /// <summary>With Allow overwriting files off: how to turn it on, its own yellow line under the title (decision R3-1); empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConflictHint))]
    public partial string ConflictHint { get; private set; } = "";

    public bool HasConflictHint => ConflictHint.Length > 0;

    /// <summary>The name already taken, shown apart from its folder (decision R3-1).</summary>
    [ObservableProperty]
    public partial string ConflictFileName { get; private set; } = "";

    [ObservableProperty]
    public partial string ConflictFolder { get; private set; } = "";

    [ObservableProperty]
    public partial bool ConflictApplyToAll { get; set; }

    [ObservableProperty]
    public partial bool CanOverwriteConflict { get; private set; } = true;

    /// <summary>Overwrite is shown only with Settings > Storage > Allow overwriting files on (decision R2-3).</summary>
    [ObservableProperty]
    public partial bool IsOverwriteOffered { get; private set; }

    /// <summary>"Apply to all" only when a batch has more files; a single Timecode job has one name (decision M5d-6).</summary>
    [ObservableProperty]
    public partial bool IsApplyToAllOffered { get; private set; } = true;

    public const string SkipConversionTip = "Do not convert this file";

    public const string SkipJobTip = "Do not add this job";

    [ObservableProperty]
    public partial string ConflictSkipTip { get; private set; } = SkipConversionTip;

    // ---------- Queue ----------

    public ObservableCollection<QueueItemViewModel> Jobs { get; } = [];

    /// <summary>The selected jobs (multi-selection of the list).</summary>
    public ObservableCollection<QueueItemViewModel> SelectedJobs { get; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = "Empty";

    [ObservableProperty]
    public partial bool HasJobs { get; private set; }

    [ObservableProperty]
    public partial bool IsActive { get; private set; }

    /// <summary>Started and not paused: the Start/Pause button shows Pause.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>Paused: jobs are frozen until Start.</summary>
    [ObservableProperty]
    public partial bool IsPaused { get; private set; }

    /// <summary>Start (or Resume) and Pause share one button.</summary>
    [RelayCommand]
    private void StartPause()
    {
        if (IsRunning)
        {
            _service.Pause();
        }
        else
        {
            _service.Start();
        }

        Tick();
    }

    // ---------- Loading files ----------

    /// <summary>
    /// Convert: adds these files to the panel's list, after those already there; a file already listed is not added twice (decision M5-9).
    /// <paramref name="resolve"/> gives a file's analysis when it arrives later.
    /// </summary>
    public void Load(IReadOnlyList<PanelFile> files, Func<string, PanelFile?>? resolve = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        var listed = new HashSet<string>(_files.Select(f => f.Path), Core.Paths.PathKey.Comparer);
        _files = [.. _files, .. files.Where(f => listed.Add(f.Path))];
        _existsCache.Clear();
        _resolveFile = resolve ?? _resolveFile;
        Replan();
    }

    /// <summary>The x of a file: takes it off the panel's list (nothing on disk, the queue is not touched).</summary>
    [RelayCommand]
    private void RemoveFile(PlannedItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        _files = [.. _files.Where(f => !Core.Paths.PathKey.AreEqual(f.Path, item.Path))];
        Replan();
    }

    /// <summary>The paths of the files loaded in the panel.</summary>
    public IReadOnlyList<string> LoadedPaths => [.. _files.Select(f => f.Path)];

    [RelayCommand]
    private void ClearFiles()
    {
        _files = [];
        _existsCache.Clear();
        Replan();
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
            }
        }
        catch (Exception ex)
        {
            _log.Warn("The output folder dialog failed", ex);
        }
    }

    /// <summary>Plans the outputs, asks about names already taken, and appends the jobs to the queue.</summary>
    [RelayCommand]
    private async Task AddToQueueAsync()
    {
        if (IsAdding)
        {
            // Another add (Timecoder) is still checking the disk or asking: one at a time, so their questions never mix
            return;
        }

        RefreshFiles();
        var settings = _conversion;
        var files = _files;
        IsAdding = true;
        try
        {
            await AddAsync(files, settings);
        }
        catch (Exception ex)
        {
            _log.Error("The jobs could not be added to the Render Queue", ex);
        }
        finally
        {
            IsAdding = false;
        }
    }

    private async Task AddAsync(List<PanelFile> files, ConversionSettings settings)
    {
        // The listed files are read here, on the UI thread; the disk (maybe a slow share) is read off the UI thread.
        // An existing file is replaced only with Settings > Storage > Allow overwriting files on (decision R2-3), listed files included, and never
        // the source of a conversion of this batch or of the queue
        var allowOverwrite = _settings.Current.AllowOverwritingFiles;
        var sources = new HashSet<string>(files.Select(f => f.Path), Core.Paths.PathKey.Comparer);
        var plan = await Task.Run(() => ConversionPlanner.Plan(files, settings, SafeExists, _service.State.IsInUse));
        bool InUse(string path) => _service.State.IsInUse(path) || sources.Contains(path);
        var answers = new ConflictAnswers();
        var taken = new HashSet<string>(plan.Where(p => p.TargetPath is not null).Select(p => p.TargetPath!), Core.Paths.PathKey.Comparer);
        var jobs = new List<IRenderJob>();
        var skipped = 0;
        foreach (var output in plan.Where(p => p.CanQueue))
        {
            var path = output.TargetPath!;
            var replace = false;
            if (output.Exists)
            {
                var choice = answers.Remembered;
                if (choice is null)
                {
                    var (asked, applyToAll) = await AskConflictAsync(path, allowOverwrite, !InUse(path));
                    answers.Answer(asked, applyToAll);
                    choice = asked;
                }

                var resolveFrom = path;
                // With the setting off an Overwrite (never offered) counts as Rename automatically
                var answer = allowOverwrite || choice != ConflictChoice.Overwrite ? choice.Value : ConflictChoice.RenameAutomatically;
                var outcome = await Task.Run(() => OutputNaming.Resolve(resolveFrom, answer, p => SafeExists(p) || taken.Contains(p), InUse));
                if (outcome.Skipped)
                {
                    skipped++;
                    continue;
                }

                replace = answer == ConflictChoice.Overwrite && Core.Paths.PathKey.AreEqual(outcome.Path!, path);
                path = outcome.Path!;
                taken.Add(path);
                if (outcome.Note is not null)
                {
                    _log.Info(outcome.Note + " " + path);
                }
            }

            jobs.Add(ConversionPlanner.Job(output, settings, path, replace));
        }

        if (jobs.Count > 0)
        {
            _service.Add(jobs);
            _log.Info($"Render Queue: {jobs.Count} job(s) added{(skipped > 0 ? $", {skipped} skipped" : "")}.");
        }

        // The list stays: the same files can go again with other choices (decision M5-9). The names just queued are now taken.
        _existsCache.Clear();
        Replan();
        Tick();
    }

    /// <summary>Checking the output names (off the UI thread).</summary>
    [ObservableProperty]
    public partial bool IsAdding { get; private set; }

    /// <summary>Add to queue is possible and no other add (Files or Timecoder) is still asking or checking the disk: one add at a time.</summary>
    public bool CanAddNow => CanAddToQueue && !IsAdding;

    partial void OnIsAddingChanged(bool value) => OnPropertyChanged(nameof(CanAddNow));

    private bool SafeExists(string path)
    {
        try
        {
            var exists = _fileExists(path);
            _existsCache[path] = exists;
            return exists;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// The list of planned outputs shows "(exists)" from what was checked off the UI thread: a name not checked yet counts as free and is
    /// checked in the background, then the list is planned again. Add to queue always checks the disk again.
    /// </summary>
    private bool CachedExists(string path)
    {
        if (_existsCache.TryGetValue(path, out var exists))
        {
            return exists;
        }

        _uncheckedPaths.Add(path);
        return false;
    }

    private void CheckPathsInBackground()
    {
        if (_uncheckedPaths.Count == 0 || _checking)
        {
            return;
        }

        var paths = _uncheckedPaths.ToList();
        _uncheckedPaths.Clear();
        _checking = true;
        _ = Task.Run(() =>
        {
            foreach (var path in paths)
            {
                SafeExists(path);
            }
        }).ContinueWith(_ => Post(() =>
        {
            _checking = false;
            Replan();
        }), TaskScheduler.Default);
    }


    /// <summary>A source or an output of a job not ended yet.</summary>
    public bool IsInUse(string path) => _service.State.IsInUse(path);

    /// <summary>The setting text the question shows when overwriting is off (decision R2-3).</summary>
    public const string OverwriteOffHint = "To replace existing files, turn on Settings > Storage > Allow overwriting files.";

    /// <summary>
    /// Adds jobs that write <paramref name="items"/> (Timecoder jobs, spec/58), with the conversion rules for a name already taken (spec/60):
    /// the question ("Apply to all" only for several files, decision M5d-6/M5d-7), Overwrite only with Allow overwriting files on and never
    /// over a file the queue uses. <paramref name="build"/> makes the job of an item for its final path and whether it may replace that
    /// file. Returns the number of jobs added (skipped ones and failures are not).
    /// </summary>
    public async Task<int> AddJobsAsync<T>(IReadOnlyList<(string Path, T Item)> items, Func<T, string, bool, IRenderJob> build)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(build);
        if (IsAdding)
        {
            return 0;
        }

        IsAdding = true;
        try
        {
            var allowOverwrite = _settings.Current.AllowOverwritingFiles;
            bool InUse(string p) => _service.State.IsInUse(p);
            var single = items.Count == 1;
            var answers = new ConflictAnswers();
            var taken = new HashSet<string>(Core.Paths.PathKey.Comparer);
            var jobs = new List<IRenderJob>();
            var skipped = 0;
            foreach (var (planned, item) in items)
            {
                var path = planned;
                var replace = false;
                if (taken.Contains(path) || InUse(path) || await Task.Run(() => SafeExists(planned)))
                {
                    var choice = answers.Remembered;
                    if (choice is null)
                    {
                        var (asked, applyToAll) = await AskConflictAsync(path, allowOverwrite, !InUse(path) && !taken.Contains(path), single);
                        answers.Answer(asked, applyToAll);
                        choice = asked;
                    }

                    var answer = allowOverwrite || choice != ConflictChoice.Overwrite ? choice.Value : ConflictChoice.RenameAutomatically;
                    var outcome = await Task.Run(() => OutputNaming.Resolve(planned, answer, p => SafeExists(p) || taken.Contains(p) || InUse(p), p => InUse(p) || taken.Contains(p)));
                    if (outcome.Skipped)
                    {
                        skipped++;
                        continue;
                    }

                    replace = answer == ConflictChoice.Overwrite && Core.Paths.PathKey.AreEqual(outcome.Path!, planned);
                    path = outcome.Path!;
                    if (outcome.Note is not null)
                    {
                        _log.Info(outcome.Note + " " + path);
                    }
                }

                taken.Add(path);
                jobs.Add(build(item, path, replace));
            }

            if (jobs.Count > 0)
            {
                _service.Add(jobs);
                _log.Info($"Render Queue: {jobs.Count} job(s) added{(skipped > 0 ? $", {skipped} skipped" : "")}.");
            }

            Tick();
            return jobs.Count;
        }
        catch (Exception ex)
        {
            _log.Error("The jobs could not be added to the Render Queue", ex);
            return 0;
        }
        finally
        {
            IsAdding = false;
        }
    }

    private Task<(ConflictChoice Choice, bool ApplyToAll)> AskConflictAsync(string path, bool overwriteAllowed, bool notInUse, bool single = false)
    {
        // A question left open must never hang its add: it ends as Skip (nothing added for that file)
        _conflict?.TrySetResult((ConflictChoice.Skip, false));
        _conflict = new TaskCompletionSource<(ConflictChoice, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        IsApplyToAllOffered = !single;
        ConflictSkipTip = single ? SkipJobTip : SkipConversionTip;
        // The name and its folder go in their own labelled lines (decision R3-1); the text says what can be done
        ConflictFileName = Path.GetFileName(path);
        ConflictFolder = Path.GetDirectoryName(path) ?? "";
        ConflictText = !overwriteAllowed ? "A file with this name is already in the output folder."
            : notInUse ? "A file with this name is already in the output folder. Overwrite deletes it for good."
            : "This file is used by a conversion: it cannot be overwritten.";
        ConflictHint = overwriteAllowed ? "" : OverwriteOffHint;
        IsOverwriteOffered = overwriteAllowed;
        CanOverwriteConflict = overwriteAllowed && notInUse;
        ConflictApplyToAll = false;
        IsConflictVisible = true;
        return _conflict.Task;
    }

    [RelayCommand]
    private void ConflictOverwrite() => AnswerConflict(ConflictChoice.Overwrite);

    [RelayCommand]
    private void ConflictRename() => AnswerConflict(ConflictChoice.RenameAutomatically);

    [RelayCommand]
    private void ConflictSkip() => AnswerConflict(ConflictChoice.Skip);

    private void AnswerConflict(ConflictChoice choice)
    {
        IsConflictVisible = false;
        _conflict?.TrySetResult((choice, ConflictApplyToAll));
    }

    // ---------- Queue commands ----------

    [RelayCommand]
    private void MoveUp() => Move(QueueMove.Up);

    [RelayCommand]
    private void MoveDown() => Move(QueueMove.Down);

    [RelayCommand]
    private void MoveToTop() => Move(QueueMove.Top);

    [RelayCommand]
    private void MoveToBottom() => Move(QueueMove.Bottom);

    /// <summary>Drag and drop: the selected queued jobs go before the job at <paramref name="insertIndex"/> (the count = at the end).</summary>
    public void MoveSelectedTo(int insertIndex)
    {
        if (_service.State.MoveTo(SelectedIds(), insertIndex))
        {
            Tick();
        }
    }

    [RelayCommand]
    private void RemoveSelected()
    {
        var ids = SelectedJobs.Where(j => j.Status == JobStatus.Queued).Select(j => j.Id).ToList();
        Ask(ids.Count == 0 ? null : $"Remove {JobCount(ids.Count)} from the queue? Nothing on disk is touched.", () =>
        {
            if (_service.Remove(ids))
            {
                Tick();
            }
        });
    }

    [RelayCommand]
    private void CancelSelected()
    {
        var ids = SelectedJobs.Where(j => j.CanCancel).Select(j => j.Id).ToList();
        Ask(ids.Count == 0 ? null : $"Cancel {JobCount(ids.Count)}? An unfinished file is deleted; finished files stay.", () =>
        {
            foreach (var id in ids)
            {
                _service.Cancel(id);
            }

            Tick();
        });
    }

    [RelayCommand]
    private void CancelJob(QueueItemViewModel? item)
    {
        if (item is not null)
        {
            _service.Cancel(item.Id);
            Tick();
        }
    }

    [RelayCommand]
    private void CancelAll()
    {
        var count = _service.State.Snapshot().Count(e => !e.IsFinished);
        Ask(count == 0 ? null : $"Cancel all {JobCount(count)}? An unfinished file is deleted; finished files stay.", CancelAllNow);
    }

    /// <summary>Cancels every job without asking (closing the app has already asked).</summary>
    public void CancelAllNow()
    {
        _service.CancelAll();
        Tick();
    }

    [RelayCommand]
    private void ClearFinished()
    {
        var count = _service.State.Snapshot().Count(e => e.IsFinished);
        Ask(count == 0 ? null : $"Take {JobCount(count)} off the list? The files stay on the disk.", () =>
        {
            if (_service.State.ClearFinished())
            {
                Tick();
            }
        });
    }

    // ---------- Confirmation of the four buttons that take jobs away (decision M5-10) ----------

    private Action? _confirmed;

    [ObservableProperty]
    public partial bool IsConfirmVisible { get; private set; }

    [ObservableProperty]
    public partial string ConfirmText { get; private set; } = "";

    private void Ask(string? question, Action action)
    {
        if (question is null)
        {
            return;
        }

        _confirmed = action;
        ConfirmText = question;
        IsConfirmVisible = true;
    }

    [RelayCommand]
    private void Confirm()
    {
        var action = _confirmed;
        _confirmed = null;
        IsConfirmVisible = false;
        action?.Invoke();
    }

    [RelayCommand]
    private void CancelConfirm()
    {
        _confirmed = null;
        IsConfirmVisible = false;
    }

    private static string JobCount(int count) => count == 1 ? "1 job" : $"{count} jobs";

    // ---------- Show a converted file in the list ----------

    /// <summary>The page selects this file in the list (the output of a finished conversion).</summary>
    public event Action<string>? RevealRequested;

    /// <summary>Explorer shows this file selected (the output of a finished job that is not in the list, decision M5d-6).</summary>
    public event Action<string>? ShowInFolderRequested;

    [RelayCommand]
    private void RevealJob(QueueItemViewModel? item)
    {
        if (item?.FinalPath is not { } path)
        {
            return;
        }

        if (item.RevealsInList)
        {
            RevealRequested?.Invoke(path);
        }
        else
        {
            ShowInFolderRequested?.Invoke(path);
        }
    }

    private void Move(QueueMove move)
    {
        if (_service.State.Move(SelectedIds(), move))
        {
            Tick();
        }
    }

    private List<long> SelectedIds() => [.. SelectedJobs.Select(j => j.Id)];

    // ---------- Refresh ----------

    /// <summary>Called by the timer (tests call it directly): the jobs, the summary and the icons of the list.</summary>
    public void Tick()
    {
        try
        {
            var state = _service.State;
            var version = state.Version;
            var snapshot = state.Snapshot();
            if (version != _shownVersion)
            {
                _shownVersion = version;
                Sync(snapshot, state.IsPaused);
                var sources = new HashSet<string>(snapshot.Where(e => !e.IsFinished).SelectMany(e => e.Job.InputPaths), Core.Paths.PathKey.Comparer);
                SourcesInQueueChanged?.Invoke(sources);
            }

            var summary = QueueEstimate.Summarize(snapshot, state.RunStartId, state.ParallelJobs, DateTimeOffset.Now);
            HasJobs = snapshot.Count > 0;
            IsActive = snapshot.Any(e => !e.IsFinished);
            IsPaused = state.IsPaused;
            IsRunning = state.IsStarted && !state.IsPaused;
            Summary = IsPaused ? "Paused - " + summary.Text
                : IsActive && !state.IsStarted ? $"{snapshot.Count(e => !e.IsFinished)} waiting for Start"
                : summary.Text;
            OverallPercent = IsActive && summary.OverallFraction is { } fraction ? Math.Round(fraction * 100, 1) : null;
            foreach (var job in Jobs)
            {
                job.RefreshElapsed(DateTimeOffset.Now);
            }

            // Files loaded before their analysis ended: look again twice a second.
            if (++_ticks % 5 == 0 && _resolveFile is not null && _files.Any(f => f.Info is null && !f.AnalysisFailed))
            {
                Replan();
            }
        }
        catch (Exception ex)
        {
            _log.Error("The Render Queue panel could not refresh", ex);
        }
    }

    /// <summary>True while the list follows the queue: a list control drops the selection of moved items, the view ignores it then.</summary>
    public bool IsSyncing { get; private set; }

    /// <summary>The list changed: the view selects <see cref="SelectedJobs"/> again.</summary>
    public event Action? JobsSynced;

    /// <summary>The view tells which jobs are selected.</summary>
    public void SetSelectedJobs(IEnumerable<QueueItemViewModel> selected)
    {
        if (IsSyncing)
        {
            return;
        }

        SelectedJobs.Clear();
        foreach (var job in selected)
        {
            SelectedJobs.Add(job);
        }

    }

    private void Sync(IReadOnlyList<QueueEntry> snapshot, bool paused)
    {
        IsSyncing = true;
        try
        {
            SyncItems(snapshot, paused);
        }
        finally
        {
            IsSyncing = false;
        }

        JobsSynced?.Invoke();
    }

    private void SyncItems(IReadOnlyList<QueueEntry> snapshot, bool paused)
    {
        var byId = Jobs.ToDictionary(j => j.Id);
        for (var i = 0; i < snapshot.Count; i++)
        {
            var entry = snapshot[i];
            if (byId.TryGetValue(entry.Id, out var item))
            {
                item.Update(entry, paused);
                var at = Jobs.IndexOf(item);
                if (at != i)
                {
                    Jobs.Move(at, i);
                }
            }
            else
            {
                Jobs.Insert(i, new QueueItemViewModel(entry, paused));
            }
        }

        var ids = snapshot.Select(e => e.Id).ToHashSet();
        for (var i = Jobs.Count - 1; i >= 0; i--)
        {
            if (!ids.Contains(Jobs[i].Id))
            {
                SelectedJobs.Remove(Jobs[i]);
                Jobs.RemoveAt(i);
            }
        }
    }

    // ---------- Plan ----------

    private void RefreshFiles()
    {
        if (_resolveFile is null)
        {
            return;
        }

        _files = [.. _files.Select(f => _resolveFile(f.Path) ?? f)];
    }

    private void Replan()
    {
        RefreshFiles();
        _uncheckedPaths.Clear();
        _plan = ConversionPlanner.Plan(_files, _conversion, CachedExists, _service.State.IsInUse);
        CheckPathsInBackground();
        // One line per file, no output names (decision M5-9): a warning icon with the reason when a file cannot be converted.
        Planned.Clear();
        foreach (var file in _files)
        {
            var problem = _plan.FirstOrDefault(p => ReferenceEquals(p.File, file) && p.Problem is not null)?.Problem;
            Planned.Add(new PlannedItemViewModel(file.Path, Path.GetFileName(file.Path), problem is not null, problem ?? file.Path));
        }

        var kinds = _files.Select(f => f.Info?.Kind ?? f.Kind).ToHashSet();
        HasFiles = _files.Count > 0;
        HasVideoFiles = kinds.Contains(MediaKind.Video);
        HasImageFiles = kinds.Contains(MediaKind.Image);
        HasAudioFiles = kinds.Contains(MediaKind.Audio);
        FilesSummary = ConversionPlanner.FilesSummary(_files);

        var functions = _plan.Where(p => p.Function is not null).Select(p => (p.Function!, p.File)).ToList();
        bool Uses(string id) => functions.Any(f => f.Item1.Id == id);
        ShowHapOptions = functions.Any(f => f.Item1 is HapFunction);
        ShowMp4Options = functions.Any(f => f.Item1 is Mp4Function);
        ShowProResOptions = Uses("prores");
        ShowImageToVideo = functions.Any(f => f.File.Info?.Kind == MediaKind.Image && f.Item1.OptionGroups.Contains(OptionGroup.ImageToVideo));
        ShowVideoFrameRate = functions.Any(f => f.File.Info?.Kind == MediaKind.Video && f.Item1.OptionGroups.Contains(OptionGroup.VideoFrameRate));
        var manyTracks = functions.Where(f => (f.File.Info?.HasAudio ?? false) && 1 + (f.File.Info?.OtherAudioTracks.Count ?? 0) > 1).ToList();
        ShowWavAudioTracks = manyTracks.Any(f => f.Item1 is WavFunction);
        ShowVideoAudioTracks = manyTracks.Any(f => f.Item1 is not WavFunction && f.File.Info?.Kind == MediaKind.Video);
        AlphaNote = functions.Any(f => f.File.Info?.HasAlpha == true && !KeepsAlpha(f.Item1))
            ? "Some files have transparency that this target drops: transparent parts become black."
            : "";
        ImageFrameText = ShowImageToVideo
            ? string.Create(CultureInfo.InvariantCulture, $"{_conversion.Options.ImageFrameCount()} frames")
            : "";

        var queueable = _plan.Count(p => p.CanQueue);
        var problems = _plan.Count - queueable;
        QueueableText = _plan.Count == 0 ? "" : problems == 0
            ? $"{queueable} output{(queueable == 1 ? "" : "s")}"
            : $"{queueable} output{(queueable == 1 ? "" : "s")}, {problems} not possible";
        CanAddToQueue = queueable > 0;
        OnPropertyChanged(nameof(CanAddNow));
        AddToQueueTip = !HasFiles ? NoFilesText
            : queueable == 0 ? "None of the files can be converted with these choices: hold the mouse over the warning icons."
            : "Add the conversions to the Render Queue; Start runs them.";
    }

    private bool KeepsAlpha(ConversionFunction function) =>
        function is ProResFunction ? ProResFunction.ProfileKeepsAlpha(_conversion.Options.ProResProfile) : function.KeepsAlpha;

    // ---------- Settings ----------

    private void ApplySettingsToFields()
    {
        _loading = true;
        try
        {
            var c = _conversion;
            VideoTarget = VideoTargets.FirstOrDefault(t => t.Id == c.VideoFunction);
            ImageTarget = ImageTargets.FirstOrDefault(t => t.Id == c.ImageFunction);
            AudioTarget = AudioTargets.FirstOrDefault(t => t.Id == c.AudioFunction);
            HapChunksEnabled = c.Options.HapChunksEnabled;
            HapChunkCount = c.Options.HapChunkCount;
            SelectedMp4Quality = Mp4Qualities.First(q => q.Value == c.Options.Mp4Quality);
            SelectedProResProfile = ProResProfiles.First(p => p.Value == c.Options.ProResProfile);
            ImageDuration = (decimal)c.Options.ImageDurationSeconds;
            ImageFrameRate = c.Options.ImageFrameRate;
            VideoFrameRate = c.Options.VideoFrameRate.Length == 0 ? SameFrameRateText : c.Options.VideoFrameRate;
            VideoFrameRateError = null;
            SelectedVideoAudioTracks = VideoAudioChoices.First(v => v.Value == c.Options.VideoAudioTracks);
            SelectedWavAudioTracks = WavAudioChoices.First(v => v.Value == c.Options.WavAudioTracks);
            SaveInSourceFolder = c.Output.SaveInSourceFolder;
            OutputFolder = c.Output.Folder ?? "";
            Suffix = c.Output.Suffix;
        }
        finally
        {
            _loading = false;
        }
    }

    private void Change(Func<ConversionSettings, ConversionSettings> change)
    {
        if (_loading)
        {
            return;
        }

        _conversion = change(_conversion).Normalized();
        _settings.Update(s => s with { Conversion = _conversion });
        Replan();
    }

    private ConversionSettings WithOptions(ConversionSettings c, Func<ConversionOptions, ConversionOptions> change) => c with { Options = change(c.Options) };

    partial void OnVideoTargetChanged(FunctionChoice? value) => Change(c => value is null ? c : c.WithFunction(MediaKind.Video, value.Id));

    partial void OnImageTargetChanged(FunctionChoice? value) => Change(c => value is null ? c : c.WithFunction(MediaKind.Image, value.Id));

    partial void OnAudioTargetChanged(FunctionChoice? value) => Change(c => value is null ? c : c.WithFunction(MediaKind.Audio, value.Id));

    /// <summary>Every switch of Chunks puts the count back to the default (decision M5-12).</summary>
    partial void OnHapChunksEnabledChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        try
        {
            HapChunkCount = ConversionOptions.DefaultHapChunks;
        }
        finally
        {
            _loading = false;
        }

        Change(c => WithOptions(c, o => o with { HapChunksEnabled = value, HapChunkCount = ConversionOptions.DefaultHapChunks }));
    }

    partial void OnHapChunkCountChanged(decimal? value) => Change(c => WithOptions(c, o => o with { HapChunkCount = (int)(value ?? ConversionOptions.DefaultHapChunks) }));

    partial void OnSelectedMp4QualityChanged(OptionChoice<Mp4Quality>? value) => Change(c => value is null ? c : WithOptions(c, o => o with { Mp4Quality = value.Value }));

    partial void OnSelectedProResProfileChanged(OptionChoice<ProResProfile>? value) => Change(c => value is null ? c : WithOptions(c, o => o with { ProResProfile = value.Value }));

    partial void OnImageDurationChanged(decimal? value) => Change(c => WithOptions(c, o => o with { ImageDurationSeconds = (double)(value ?? 1) }));

    partial void OnImageFrameRateChanged(string value)
    {
        if (FrameRate.TryParse(value, out var rate))
        {
            ImageFrameRateError = null;
            Change(c => WithOptions(c, o => o with { ImageFrameRate = rate.Label }));
        }
        else
        {
            ImageFrameRateError = "A frame rate from 1 to 240, like 25 or 12.5";
        }
    }

    partial void OnVideoFrameRateChanged(string value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0 || string.Equals(text, SameFrameRateText, StringComparison.OrdinalIgnoreCase))
        {
            VideoFrameRateError = null;
            Change(c => WithOptions(c, o => o with { VideoFrameRate = "" }));
        }
        else if (FrameRate.TryParse(text, out var rate))
        {
            VideoFrameRateError = null;
            Change(c => WithOptions(c, o => o with { VideoFrameRate = rate.Label }));
        }
        else
        {
            VideoFrameRateError = "Same as source, or a frame rate from 1 to 240, like 25 or 29.97";
        }
    }

    partial void OnSelectedVideoAudioTracksChanged(OptionChoice<VideoAudioTracks>? value) => Change(c => value is null ? c : WithOptions(c, o => o with { VideoAudioTracks = value.Value }));

    partial void OnSelectedWavAudioTracksChanged(OptionChoice<WavAudioTracks>? value) => Change(c => value is null ? c : WithOptions(c, o => o with { WavAudioTracks = value.Value }));

    partial void OnSaveInSourceFolderChanged(bool value) => Change(c => c with { Output = c.Output with { SaveInSourceFolder = value } });

    partial void OnOutputFolderChanged(string value) => Change(c => c with { Output = c.Output with { Folder = string.IsNullOrWhiteSpace(value) ? null : value.Trim() } });

    partial void OnSuffixChanged(string value) => Change(c => c with { Output = c.Output with { Suffix = value ?? "" } });

    private static IReadOnlyList<FunctionChoice> Targets(MediaKind kind) =>
        [.. ConversionCatalog.All.Where(f => f.Inputs.Contains(kind)).Select(f => new FunctionChoice(f.Id, f.Label))];

    /// <summary>Progress of the current run, 0-100, while jobs are active (spec/60 "overall progress bar"); null otherwise.</summary>
    [ObservableProperty]
    public partial double? OverallPercent { get; private set; }

    /// <summary>The window closed: no more refreshes.</summary>
    public void StopTimer() => _timer?.Stop();

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }
}

/// <summary>One job row of the queue.</summary>
public sealed partial class QueueItemViewModel : ObservableObject
{
    public QueueItemViewModel(QueueEntry entry, bool paused = false)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Id = entry.Id;
        Kind = entry.Job.Kind;
        KindLabel = entry.Job.Kind switch
        {
            JobKind.Timecode => "Timecode",
            JobKind.Slideshow => "Slideshow",
            JobKind.Cut => "Cut",
            _ => "Convert",
        };
        Update(entry, paused);
    }

    public long Id { get; }

    /// <summary>The kind of job: the row shows its function's icon (decision M5-9).</summary>
    public JobKind Kind { get; }

    public bool IsConversion => Kind == JobKind.Conversion;

    public bool IsTimecode => Kind == JobKind.Timecode;

    public bool IsSlideshow => Kind == JobKind.Slideshow;

    public bool IsCut => Kind == JobKind.Cut;

    /// <summary>A done conversion or cut is a row under its source in the list (spec/59): it is selected there.</summary>
    public bool RevealsInList => IsConversion || IsCut;

    /// <summary>A done conversion or cut is selected in the list; other outputs are not listed: Explorer shows them (decision M5d-6).</summary>
    public string RevealTip => RevealsInList ? "Select in the list" : "Show in folder";

    /// <summary>The kind of job, as the row's icon tooltip (spec/60: each row shows its kind).</summary>
    public string KindLabel { get; }

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    /// <summary>Where the output was saved (a name taken meanwhile gets a number), once the job is done.</summary>
    [ObservableProperty]
    public partial string? FinalPath { get; private set; }

    /// <summary>Done with a file on the disk: the row offers to select it in the list.</summary>
    [ObservableProperty]
    public partial bool CanReveal { get; private set; }

    [ObservableProperty]
    public partial JobStatus Status { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    [ObservableProperty]
    public partial double Percent { get; private set; }

    [ObservableProperty]
    public partial string ProgressText { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsLocked { get; private set; }

    [ObservableProperty]
    public partial bool CanCancel { get; private set; }

    [ObservableProperty]
    public partial bool IsFailed { get; private set; }

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = "";

    private QueueEntry? _entry;

    public void Update(QueueEntry entry, bool paused = false)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entry = entry;
        FinalPath = entry.Status == JobStatus.Done ? entry.OutputPath ?? entry.Job.OutputPath : null;
        CanReveal = FinalPath is not null;
        Name = Path.GetFileName(FinalPath ?? entry.Job.OutputPath);
        Status = entry.Status;
        IsLocked = entry.IsLocked;
        CanCancel = !entry.IsFinished && !entry.CancelRequested;
        IsFailed = entry.Status == JobStatus.Failed;
        Percent = Math.Round((entry.Progress ?? 0) * 100, 1);
        StatusText = entry.CancelRequested && entry.Status == JobStatus.Running ? "Cancelling"
            : paused && entry.Status == JobStatus.Running ? "Paused"
            : entry.Status switch
        {
            JobStatus.Queued => "Queued",
            JobStatus.Running => "Running",
            JobStatus.Done => "Done",
            JobStatus.Failed => "Failed",
            JobStatus.Skipped => "Skipped",
            _ => "Cancelled",
        };
        // The paths are no longer written under the name (decision M5-10): the tooltip has the output, the source and the message,
        // each name apart from its folder (decision R3-1).
        ToolTip = JobToolTip(FinalPath ?? entry.Job.OutputPath, entry.Job.InputPaths,
            entry.Status == JobStatus.Failed ? entry.Message ?? "Failed" : entry.Message);
        RefreshElapsed(DateTimeOffset.Now);
    }

    /// <summary>"Output  a.mov / Folder  D:\M / Source  a.mp4 / Folder  D:\In / message": a source folder only when it differs from the output's.</summary>
    internal static string JobToolTip(string output, IReadOnlyList<string> sources, string? message)
    {
        var lines = new List<string>();
        var outputFolder = Path.GetDirectoryName(output) ?? "";
        lines.Add("Output   " + Path.GetFileName(output));
        lines.Add("Folder   " + outputFolder);
        foreach (var source in sources)
        {
            var folder = Path.GetDirectoryName(source) ?? "";
            lines.Add("Source   " + Path.GetFileName(source));
            if (!Core.Paths.PathKey.AreEqual(folder, outputFolder))
            {
                lines.Add("Folder   " + folder);
            }
        }

        if (!string.IsNullOrEmpty(message))
        {
            lines.Add(message);
        }

        return string.Join(Environment.NewLine, lines);
    }

    public void RefreshElapsed(DateTimeOffset now)
    {
        if (_entry is not { } entry)
        {
            return;
        }

        var percent = string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(Percent):0}%");
        ProgressText = entry.Status switch
        {
            JobStatus.Running => entry.Speed is { } speed ? string.Create(CultureInfo.InvariantCulture, $"{percent} - {speed:0.##}x") : percent,
            JobStatus.Done when entry.StartedAt is { } start && entry.EndedAt is { } end => Elapsed(end - start),
            _ => "",
        };
        _ = now;
    }

    private static string Elapsed(TimeSpan time) => time.TotalHours >= 1
        ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
