using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Infrastructure.Frames;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Sound;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// The Cutter page (spec/59, decisions M5f-1 .. M5f-9): one file at a time; a large frame from the Frame viewer engine (video) or a waveform
/// (sound), a bar with the kept parts and the In/Out marks, the parts table, the Joins and Export cards and Add to queue. The parts math, the
/// timeline and the commands are in Core; the file uses the analysis of the Files list; the jobs go in the shared Render Queue.
/// This file: the file, the cursor, the marks and the parts. CutterPageViewModel.Export.cs: joins, export, output and the queue.
/// </summary>
public sealed partial class CutterPageViewModel : PageViewModel, IDisposable
{
    public const string EmptyText = "Drop a video or audio file here, use Open..., or \"Send to Cutter\" on the Files page.";
    public const string EmptyQueueText = "No jobs. Open a file, mark the parts to keep, press Add to queue, then Start.";
    public const string WaitingText = "Analysing the file...";

    private readonly IWaveformReader? _waveformReader;
    private readonly IAudioScrubber? _scrubber;
    private readonly Func<string?, Task<string?>> _pickFile;
    private readonly IAppLog _log;
    private List<CutPart> _parts = [];
    private CancellationTokenSource? _waveformCancel;
    private bool _opened;
    private double _videoSeekOffset;
    private bool _hasSeekOffset;
    private double _videoStartTime;
    private int _scrubRun;

    public CutterPageViewModel(
        SettingsService settings, FilesPageViewModel files, IFrameService? frames, IWaveformReader? waveform,
        Func<string?, Task<string?>> pickFile, Func<string?, Task<string?>> pickFolder, Func<string, bool> directoryExists, IAppLog log,
        IAudioScrubber? scrubber = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Queue = files ?? throw new ArgumentNullException(nameof(files));
        _waveformReader = waveform;
        _scrubber = scrubber;
        _pickFile = pickFile ?? throw new ArgumentNullException(nameof(pickFile));
        _pickFolder = pickFolder ?? throw new ArgumentNullException(nameof(pickFolder));
        _directoryExists = directoryExists ?? throw new ArgumentNullException(nameof(directoryExists));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        Frames = new FrameSideViewModel(frames ?? new UnavailableFrameService(), log, "Cutter");
        Frames.FrameChanged += (_, _) => OnFrameChanged();
        Frames.IndexChanged += (_, _) => OnIndexChanged();
        InitExport();
        Queue.MediaChanged += (_, _) => TryBegin(fromEvent: true);
    }

    public override string Title => "Cutter";

    /// <summary>The Files page: the analysis of the file, the Render Queue and its shared panel (spec/20).</summary>
    public FilesPageViewModel Queue { get; }

    /// <summary>The Frame viewer engine for a video (spec/50): the exact frame, its number and the frame index.</summary>
    public FrameSideViewModel Frames { get; }

    // ---------- The file ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile), nameof(IsEmpty))]
    public partial string SourcePath { get; private set; } = "";

    public bool HasFile => SourcePath.Length > 0;

    public bool IsEmpty => SourcePath.Length == 0;

    [ObservableProperty]
    public partial string FileTitle { get; private set; } = "";

    /// <summary>The file as cut: null while it is analysed, or when it cannot be cut.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVideo), nameof(IsAudio), nameof(IsReady), nameof(WantsWaveform), nameof(CanShowVideoWaveform), nameof(ShowFrame))]
    public partial CutSource? Source { get; private set; }

    public bool IsReady => Source is not null;

    public bool IsVideo => Source?.Kind == MediaKind.Video;

    public bool IsAudio => Source?.Kind == MediaKind.Audio;

    /// <summary>The large frame (a video); a sound file has only the bar and its waveform.</summary>
    public bool ShowFrame => IsVideo;

    /// <summary>"Analysing the file..." or why it cannot be cut; empty once it is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFileState))]
    public partial string FileState { get; private set; } = "";

    public bool HasFileState => FileState.Length > 0;

    [ObservableProperty]
    public partial bool FileStateIsError { get; private set; }

    /// <summary>Seconds from the first frame to the end of the file: the bar.</summary>
    [ObservableProperty]
    public partial double Duration { get; private set; }

    /// <summary>Opens a file (drop, Open..., Send to Cutter): the parts and marks of the previous file go; the file joins the Files list.</summary>
    public void OpenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        CloseFile();
        SourcePath = path;
        FileTitle = Path.GetFileName(path);
        FileName = CutterPage.ProposedName(path, Suffix);
        FileState = WaitingText;
        FileStateIsError = false;
        Queue.ImportMissing([path]);
        TryBegin(fromEvent: false);
    }

    /// <summary>"Send to Cutter" on the Files page: the file opens, unless it is the one already open (its parts stay).</summary>
    public void Send(string path)
    {
        if (!Core.Paths.PathKey.Comparer.Equals(path, SourcePath))
        {
            OpenPath(path);
        }
    }

    [RelayCommand]
    private async Task OpenFileAsync()
    {
        try
        {
            var start = HasFile ? Path.GetDirectoryName(SourcePath) : null;
            if (await _pickFile(start) is { } path)
            {
                OpenPath(path);
            }
        }
        catch (Exception ex)
        {
            _log.Warn("The Cutter file dialog failed", ex);
        }
    }

    [RelayCommand]
    private void CloseFile()
    {
        StopScrub();
        _waveformCancel?.Cancel();
        _waveformCancel = null;
        Frames.Close();
        _opened = false;
        _hasSeekOffset = false;
        _videoSeekOffset = 0;
        _videoStartTime = 0;
        OnPropertyChanged(nameof(WaveformOffset));
        Source = null;
        SourcePath = "";
        FileTitle = "";
        FileState = "";
        Waveform = null;
        IsWaveformLoading = false;
        Position = 0;
        Duration = 0;
        MarkIn = null;
        MarkOut = null;
        _parts = [];
        SyncRows();
        Refresh();
    }

    /// <summary>The analysis of the Files list arrived (or the file was there): the file opens once it is a finished video or audio analysis.</summary>
    private void TryBegin(bool fromEvent)
    {
        if (_opened || !HasFile)
        {
            return;
        }

        var media = Queue.MediaOf(SourcePath);
        if (media is null)
        {
            if (fromEvent && !Queue.IsScanning)
            {
                ShowFileError(CutterPage.NotReadable);
            }

            return;
        }

        var (state, info) = media.Value;
        if (state == MediaProbeState.Pending)
        {
            FileState = WaitingText;
            return;
        }

        if (CutSource.From(SourcePath, state, info) is not { } source)
        {
            ShowFileError(CutterPage.NotReadable);
            return;
        }

        _opened = true;
        Source = source;
        FileState = "";
        Duration = source.DurationSeconds ?? 0;
        if (source.Kind == MediaKind.Video)
        {
            _ = Frames.OpenAsync(source.Path, null);
        }

        StartWaveform();
        Refresh();
    }

    private void ShowFileError(string text)
    {
        FileState = text;
        FileStateIsError = true;
        Refresh();
    }

    /// <summary>The source with what the frame index knows: the first frame's distance from the container start (spec/50 timecodes start there).</summary>
    /// <summary>The source for jobs and the preview; a video only once its first frame is known (every time on the bar counts from it).</summary>
    private CutSource? SourceForJobs => Source is { Kind: MediaKind.Video } s ? (_hasSeekOffset ? s with { SeekOffset = _videoSeekOffset } : null) : Source;

    /// <summary>Seconds of the file at the bar's 0: the waveform starts at the start of the file, a video's bar at its first frame.</summary>
    public double WaveformOffset => IsVideo && _hasSeekOffset ? _videoSeekOffset : 0;

    // ---------- Cursor ----------

    /// <summary>The cursor: seconds since the first frame (the start of the frame on screen for a video).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    public partial double Position { get; private set; }

    public string PositionText => Source is null ? "" : CutterPage.Time(Position, Source);

    public const string GoToHelp = "Type a time (" + CutTime.Help + ") or, for a video, a frame number after f (f250), then Enter";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoToError), nameof(GoToTip))]
    public partial string GoToText { get; set; } = "";

    public string? GoToError => GoToText.Trim().Length == 0 ? null : GoToFrame(GoToText) is not null ? null : CutTime.Parse(GoToText, Source).Error;

    public string GoToTip => GoToError ?? GoToHelp;

    /// <summary>Go to: a time as every time of the page (decision M5f-11), or a frame number after f for a video, as in the Frame viewer (spec/50).</summary>
    [RelayCommand]
    private void GoTo()
    {
        if (Source is null)
        {
            return;
        }

        if (GoToFrame(GoToText) is { } frame)
        {
            Frames.ShowFrame((int)Math.Clamp(frame - 1, 0, int.MaxValue), backFill: false);
            FollowRequestedFrame();
            return;
        }

        if (CutTime.Parse(GoToText, Source) is { IsValid: true } time)
        {
            SeekTo(time.Seconds, final: true);
        }
    }

    /// <summary>"f250": the frame number typed for a video; null for anything else.</summary>
    private long? GoToFrame(string text) =>
        IsVideo && text.TrimStart() is ['f' or 'F', ..] && GoToParser.Parse(text) is { IsValid: true, Kind: GoToKind.Frame } target ? target.FrameNumber : null;

    /// <summary>The bar was clicked or dragged: a quick preview while dragging, the exact frame on release.</summary>
    public void SeekTo(double seconds, bool final)
    {
        if (Source is null)
        {
            return;
        }

        seconds = Math.Clamp(seconds, 0, Duration > 0 ? Duration : double.MaxValue);
        if (IsVideo)
        {
            var time = Frames.FirstTime + seconds;
            if (final)
            {
                Frames.ShowTime(time, exact: true, backFill: false);
            }
            else
            {
                Frames.ShowPreview(time);
            }

            Position = seconds;
            return;
        }

        Position = seconds;
    }

    /// <summary>The step keys (decision M5f-8): a frame or 10 ms, a second with Shift; Home and End.</summary>
    public void Step(FrameStep step, bool shift = false)
    {
        if (Source is null)
        {
            return;
        }

        if (IsVideo)
        {
            StepVideo(step, shift);
            FollowRequestedFrame();
            return;
        }

        Position = step switch
        {
            FrameStep.First => 0,
            FrameStep.Last => Duration,
            _ => CutterPage.Step(Position, CutterPage.AudioStep(shift), step == FrameStep.Next ? 1 : -1, Duration),
        };
    }

    private void StepVideo(FrameStep step, bool shift)
    {
        if (!Frames.IsOpen || Frames.Source is null)
        {
            return;
        }

        if (step is FrameStep.Next or FrameStep.Previous && shift)
        {
            var second = Math.Max(1, (int)Math.Round(Source?.Rate?.Value ?? 25));
            Frames.ShowFrame(Math.Max(0, Frames.Current + (step == FrameStep.Next ? second : -second)), backFill: step == FrameStep.Previous);
            return;
        }

        if (!Frames.IsExact && Frames.Frame is not null && step is FrameStep.Next or FrameStep.Previous)
        {
            Frames.StepByTime(step == FrameStep.Next ? 1 : -1);
            return;
        }

        if (step == FrameStep.Last && !Frames.CanGoLast)
        {
            SeekTo(Duration, final: true);
            return;
        }

        Frames.ShowFrame(FrameStepper.Target(step, Frames.Current, Frames.Count), backFill: step == FrameStep.Previous);
    }

    [RelayCommand]
    private void First() => Step(FrameStep.First);

    [RelayCommand]
    private void Previous() => Step(FrameStep.Previous);

    [RelayCommand]
    private void Next() => Step(FrameStep.Next);

    [RelayCommand]
    private void Last() => Step(FrameStep.Last);

    /// <summary>A known frame was asked for: the cursor is on it at once (I and O must not take the frame still on screen).</summary>
    private void FollowRequestedFrame()
    {
        if (IsVideo && Frames.IsExact && Frames.Current < Frames.Index.Count)
        {
            Position = Frames.Index.TimecodeOf(Frames.Current);
        }
    }

    private void OnFrameChanged()
    {
        if (Frames.Frame is { } frame && !Frames.IsPreview)
        {
            Position = Frames.IsExact && Frames.Current < Frames.Index.Count
                ? Frames.Index.TimecodeOf(Frames.Current)
                : Math.Max(0, frame.Time - Frames.FirstTime);
        }

        _ = RenderFrameAsync(Frames.Frame);
    }

    private int _renderVersion;

    private async Task RenderFrameAsync(DecodedFrame? frame)
    {
        var version = ++_renderVersion;
        try
        {
            var image = frame is null ? null : await Task.Run(() => FrameSideViewModel.Render(frame, FrameViewMode.Normal));
            if (version != _renderVersion)
            {
                image?.Dispose();
                return;
            }

            Frames.SetImage(image);
        }
        catch (Exception ex)
        {
            _log.Error("Cutter: drawing a frame failed.", ex);
        }
    }

    private void OnIndexChanged()
    {
        if (!_hasSeekOffset && Frames.Index.Count > 0 && Frames.Info is { } info)
        {
            _videoSeekOffset = Frames.Index.TimeOf(0) - info.StartTime;
            _videoStartTime = info.StartTime;
            _hasSeekOffset = true;
            OnPropertyChanged(nameof(WaveformOffset));
        }

        if (Frames.Index.IsComplete && Frames.Duration > Duration)
        {
            Duration = Frames.Duration;
        }

        Refresh();
    }

    // ---------- Marks and parts ----------

    /// <summary>The In mark waiting for its Out (or the reverse): seconds since the first frame.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MarksText))]
    public partial double? MarkIn { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MarksText))]
    public partial double? MarkOut { get; private set; }

    public string MarksText => Source is null ? ""
        : MarkIn is { } a ? $"In {CutterPage.Time(a, Source)}: press O at the end"
        : MarkOut is { } b ? $"Out {CutterPage.Time(b, Source)}: press I at the start"
        : "";

    /// <summary>"Remove this part" (spec/59): the next marked section is taken out instead of kept.</summary>
    [ObservableProperty]
    public partial bool IsRemoveMode { get; set; }

    public ObservableCollection<CutterPartRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(DeletePartCommand))]
    public partial CutterPartRowViewModel? SelectedRow { get; set; }

    /// <summary>The kept parts as the bar draws them.</summary>
    public IReadOnlyList<CutPart> Parts => _parts;

    public bool HasParts => _parts.Count > 0;

    /// <summary>I: the start of the part is the frame on screen (its start).</summary>
    [RelayCommand]
    private void SetIn()
    {
        // Marked while the sound plays: the mark goes where the cursor is now, not on the frame still on screen
        StopScrub();
        if (Source is null)
        {
            return;
        }

        FollowRequestedFrame();
        MarkIn = Position;
        if (MarkOut is not null)
        {
            Complete();
        }
    }

    /// <summary>O: the frame on screen is kept, so the part ends where the next frame starts.</summary>
    [RelayCommand]
    private void SetOut()
    {
        StopScrub();
        if (Source is null)
        {
            return;
        }

        MarkOut = EndOfCursor();
        if (MarkIn is not null)
        {
            Complete();
        }
    }

    private double EndOfCursor()
    {
        if (!IsVideo)
        {
            return Position;
        }

        if (Frames.IsExact && Frames.Index.Count > 0)
        {
            return CutParts.EndAfterFrame(Frames.Index, Frames.Current, Duration > 0 ? Duration : null);
        }

        var frame = 1 / (Source?.Rate?.Value ?? 25);
        return Duration > 0 ? Math.Min(Duration, Position + frame) : Position + frame;
    }

    private void Complete()
    {
        if (MarkIn is not { } a || MarkOut is not { } b)
        {
            return;
        }

        var duration = Duration > 0 ? Duration : (double?)null;
        SetParts(IsRemoveMode ? CutParts.Remove(_parts, a, b, duration) : CutParts.Keep(_parts, a, b, duration));
        MarkIn = null;
        MarkOut = null;
    }

    [RelayCommand]
    private void ClearMarks()
    {
        MarkIn = null;
        MarkOut = null;
    }

    private bool CanChangeRow() => SelectedRow is not null;

    [RelayCommand(CanExecute = nameof(CanChangeRow))]
    private void DeletePart(CutterPartRowViewModel? row)
    {
        row ??= SelectedRow;
        if (row is null || row.Index >= _parts.Count)
        {
            return;
        }

        var index = row.Index;
        SetParts(CutParts.Delete(_parts, index));
        SelectedRow = Rows.Count == 0 ? null : Rows[Math.Clamp(index, 0, Rows.Count - 1)];
    }

    [RelayCommand]
    private void ClearParts()
    {
        SetParts([]);
        SelectedRow = null;
    }

    /// <summary>Moves a part (drag in the table, Alt+Up / Alt+Down); the selection follows it.</summary>
    public void MovePart(int from, int to)
    {
        if (from < 0 || from >= _parts.Count || to < 0 || to >= _parts.Count || from == to)
        {
            return;
        }

        SetParts(CutParts.Move(_parts, from, to));
        SelectedRow = Rows[to];
    }

    private int SelectedIndex => SelectedRow?.Index ?? -1;

    private bool CanMoveUp() => SelectedIndex > 0;

    private bool CanMoveDown() => SelectedIndex >= 0 && SelectedIndex < _parts.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => MovePart(SelectedIndex, SelectedIndex - 1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => MovePart(SelectedIndex, SelectedIndex + 1);

    /// <summary>A row was chosen: the cursor goes to the start of its part.</summary>
    partial void OnSelectedRowChanged(CutterPartRowViewModel? value)
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        if (value is not null && value.Index < _parts.Count)
        {
            SeekTo(_parts[value.Index].Start, final: true);
        }
    }

    private void SetParts(IReadOnlyList<CutPart> parts)
    {
        _parts = [.. parts];
        SyncRows();
        Refresh();
    }

    private void SyncRows()
    {
        var selected = SelectedIndex;
        Rows.Clear();
        for (var i = 0; i < _parts.Count; i++)
        {
            Rows.Add(new CutterPartRowViewModel(i, _parts[i], OnRowJoinChanged, (row, field, text) => Edited(row, field, text).Error));
        }

        if (selected >= 0 && selected < Rows.Count)
        {
            SelectedRow = Rows[selected];
        }

        OnPropertyChanged(nameof(Parts));
        OnPropertyChanged(nameof(HasParts));
    }

    private void OnRowJoinChanged(CutterPartRowViewModel row)
    {
        if (row.Index < _parts.Count)
        {
            _parts[row.Index] = _parts[row.Index] with { JoinAfter = row.Join };
            Refresh();
        }
    }

    /// <summary>
    /// Applies the time typed in a row (decision M5f-11): a new start keeps the end, a new end the start, a new length keeps the start. False when
    /// it is refused: the row says why and nothing changes. The same text as shown changes nothing.
    /// </summary>
    public bool CommitEdit(CutterPartRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Editing == CutPartField.None)
        {
            return true;
        }

        if (row.EditUnchanged)
        {
            row.EndEdit();
            return true;
        }

        var (part, error) = Edited(row, row.Editing, row.EditText);
        if (part is null)
        {
            row.Refuse(error ?? "This time cannot be used.");
            return false;
        }

        // The row is updated in place: rebuilding the rows here would swap them under a click on another row, and move the selection and the cursor
        row.EndEdit();
        _parts = [.. _parts];
        _parts[row.Index] = part;
        row.Update(part);
        OnPropertyChanged(nameof(Parts));
        Refresh();
        return true;
    }

    private (CutPart? Part, string? Error) Edited(CutterPartRowViewModel row, CutPartField field, string text)
    {
        if (Source is null || row.Index >= _parts.Count)
        {
            return (null, "The part is no longer in the table.");
        }

        var time = CutTime.Parse(text, Source);
        return time.IsValid ? CutParts.Edit(_parts[row.Index], field, time.Seconds, Duration > 0 ? Duration : null, 0.5 / CutTime.Units(Source).PerSecond) : (null, time.Error);
    }

    // ---------- Sound while an arrow is held (decision M5f-9) ----------

    /// <summary>The sound can be heard: a file with sound where the waveform is shown.</summary>
    public bool CanScrub => _scrubber is not null && WantsWaveform && (!IsVideo || _hasSeekOffset);

    [ObservableProperty]
    public partial bool IsScrubbing { get; private set; }

    /// <summary>The arrow is held: the sound plays from the cursor in its direction (backwards reversed) and the cursor follows it.</summary>
    public void StartScrub(int direction)
    {
        if (!CanScrub || IsScrubbing || Source is not { } source || _scrubber is null)
        {
            return;
        }

        IsScrubbing = true;
        var run = ++_scrubRun;
        var start = Position;
        var offset = source.Kind == MediaKind.Video ? _videoSeekOffset : 0;
        var sign = direction >= 0 ? 1 : -1;
        _scrubber.Start(source.Path, 0, start + offset, sign, played => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (IsScrubbing && run == _scrubRun)
            {
                Position = Math.Clamp(start + (sign * played), 0, Duration > 0 ? Duration : double.MaxValue);
            }
        }));
    }

    /// <summary>The arrow was released: the sound stops; a video shows the exact frame where the cursor stopped.</summary>
    public void StopScrub()
    {
        if (!IsScrubbing)
        {
            return;
        }

        IsScrubbing = false;
        _scrubRun++;
        _scrubber?.StopSound();
        if (IsVideo)
        {
            SeekTo(Position, final: true);
        }
    }

    // ---------- Waveform ----------

    [ObservableProperty]
    public partial Waveform? Waveform { get; private set; }

    [ObservableProperty]
    public partial bool IsWaveformLoading { get; private set; }

    /// <summary>A sound file always; a video with sound when the Waveform box is on (decision M5f-8).</summary>
    public bool WantsWaveform => Source is { HasAudio: true } s && (s.Kind == MediaKind.Audio || ShowVideoWaveform);

    public bool CanShowVideoWaveform => Source is { Kind: MediaKind.Video, HasAudio: true };

    private void StartWaveform()
    {
        OnPropertyChanged(nameof(CanShowVideoWaveform));
        if (!WantsWaveform || Waveform is not null || IsWaveformLoading || _waveformReader is not { } reader || Source is not { } source)
        {
            return;
        }

        _waveformCancel?.Cancel();
        var cancel = _waveformCancel = new CancellationTokenSource();
        IsWaveformLoading = true;
        _ = LoadWaveformAsync(reader, source, cancel.Token);
    }

    private async Task LoadWaveformAsync(IWaveformReader reader, CutSource source, CancellationToken cancellationToken)
    {
        try
        {
            var waveform = await Task.Run(() => reader.ReadAsync(source.Path, 0, source.DurationSeconds ?? 0, cancellationToken), cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
            {
                Waveform = waveform;
            }
        }
        catch (OperationCanceledException)
        {
            // Another file was opened.
        }
        catch (Exception ex)
        {
            _log.Warn("Cutter: the waveform could not be made", ex);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsWaveformLoading = false;
            }
        }
    }

    public void Dispose()
    {
        StopScrub();
        _waveformCancel?.Cancel();
        _waveformCancel?.Dispose();
        Frames.Dispose();
    }
}

/// <summary>No frame engine (tests without one): a video shows why instead of a frame.</summary>
internal sealed class UnavailableFrameService : IFrameService
{
    public Task<FrameOpenResult> OpenAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(new FrameOpenResult(null, "The frames of this file cannot be shown."));
}
