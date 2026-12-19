using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Ltc;

namespace SeekAndDecode.App.ViewModels;

/// <summary>One row of the Segments list (spec/58 "Read tab").</summary>
public sealed record LtcSegmentRow(string Position, string Timecodes, string Direction, string Frames, string Rate, string End, bool IsBackward);

/// <summary>
/// The Read tab of the Timecoder page (spec/58 "Read tab", decisions M5d2-1, M5d2-2): one file, its audio stream and channel, a read of the
/// whole file off the UI thread with progress and Cancel, the start of the file, the segments and the declared timecode. Choosing another
/// file, stream or channel clears the result. Never changes the file.
/// </summary>
public sealed partial class TimecodeReadViewModel : ObservableObject, IDisposable
{
    public const string DropHint = "Drag a video or audio file here, or press Browse...";
    public const string CopiedText = "Report copied";

    private readonly ILtcFileReader _reader;
    private readonly Func<string?, Task<string?>> _pickFile;
    private readonly SettingsService _settings;
    private readonly IAppLog _log;
    private CancellationTokenSource? _work;
    private LtcFileInfo? _file;
    private LtcReadResult? _result;
    private bool _loading;

    public TimecodeReadViewModel(ILtcFileReader reader, Func<string?, Task<string?>> pickFile, SettingsService settings, IAppLog log)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _pickFile = pickFile ?? throw new ArgumentNullException(nameof(pickFile));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _loading = true;
        Channel = _settings.Current.Timecoder.ReadChannel;
        _loading = false;
        _settings.Reset += (_, _) =>
        {
            _loading = true;
            Channel = _settings.Current.Timecoder.ReadChannel;
            _loading = false;
        };
    }

    public ObservableCollection<LtcAudioTrack> Tracks { get; } = [];

    public ObservableCollection<LtcSegmentRow> Segments { get; } = [];

    [ObservableProperty]
    public partial string? FilePath { get; private set; }

    /// <summary>Container, length and audio of the file, or why it cannot be read.</summary>
    [ObservableProperty]
    public partial string FileDetails { get; private set; } = DropHint;

    [ObservableProperty]
    public partial string? FileError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStereo), nameof(IsMono))]
    public partial LtcAudioTrack? SelectedTrack { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLeft), nameof(IsRight), nameof(IsMix))]
    public partial LtcChannel Channel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanRead))]
    public partial bool IsProbing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanRead))]
    public partial bool IsReading { get; private set; }

    [ObservableProperty]
    public partial double Percent { get; private set; }

    /// <summary>What is running ("Reading the audio... 42 %"), or the last outcome ("Cancelled", an error).</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasResult { get; private set; }

    [ObservableProperty]
    public partial bool IsFound { get; private set; }

    [ObservableProperty]
    public partial string NotFoundText { get; private set; } = "";

    [ObservableProperty]
    public partial string StartText { get; private set; } = "";

    [ObservableProperty]
    public partial string FirstText { get; private set; } = "";

    [ObservableProperty]
    public partial string LastText { get; private set; } = "";

    [ObservableProperty]
    public partial string RateText { get; private set; } = "";

    [ObservableProperty]
    public partial string DropFrameText { get; private set; } = "";

    [ObservableProperty]
    public partial string UserBitsText { get; private set; } = "";

    [ObservableProperty]
    public partial string LevelText { get; private set; } = "";

    [ObservableProperty]
    public partial string DeclaredText { get; private set; } = "";

    [ObservableProperty]
    public partial string SegmentsTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string MoreSegmentsText { get; private set; } = "";

    [ObservableProperty]
    public partial string CopyStatus { get; private set; } = "";

    public bool HasSeveralTracks => Tracks.Count > 1;

    public bool IsStereo => SelectedTrack is { IsMono: false };

    public bool IsMono => SelectedTrack is { IsMono: true };

    public bool IsBusy => IsProbing || IsReading;

    public bool CanRead => SelectedTrack is not null && !IsBusy;

    public bool IsLeft
    {
        get => Channel == LtcChannel.Left;
        set
        {
            if (value)
            {
                Channel = LtcChannel.Left;
            }
        }
    }

    public bool IsRight
    {
        get => Channel == LtcChannel.Right;
        set
        {
            if (value)
            {
                Channel = LtcChannel.Right;
            }
        }
    }

    public bool IsMix
    {
        get => Channel == LtcChannel.Mix;
        set
        {
            if (value)
            {
                Channel = LtcChannel.Mix;
            }
        }
    }

    /// <summary>The whole result as text for Copy report (decision M5d2-2); null without a result.</summary>
    public string? ReportText => _result is { } result && _file is { } file && SelectedTrack is { } track
        ? LtcReport.Text(file.Path, track.Label, ChannelLabel(track), result, file.Declared)
        : null;

    public void Dispose()
    {
        _work?.Cancel();
        _work?.Dispose();
    }

    public void NoteCopied() => CopyStatus = CopiedText;

    public void NoteCopyFailed(Exception ex)
    {
        _log.Warn("The timecode report could not be copied", ex);
        CopyStatus = "Could not copy: " + ex.Message;
    }

    /// <summary>Opens a file (Browse... or a drop): probed off the UI thread; the old result goes.</summary>
    public async Task OpenAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        IsReading = false; // a read still running belongs to the old file: Restart cancels it
        var work = Restart();
        ClearResult();
        Tracks.Clear();
        OnPropertyChanged(nameof(HasSeveralTracks));
        _file = null;
        SelectedTrack = null;
        FilePath = path;
        FileError = null;
        FileDetails = "Reading the file details...";
        Status = "";
        IsProbing = true;
        try
        {
            var folder = Path.GetDirectoryName(path) ?? "";
            _settings.Update(s => s with { Timecoder = s.Timecoder with { ReadFolder = folder } });
            var file = await Task.Run(() => _reader.ProbeAsync(path, work.Token), work.Token);
            if (work.IsCancellationRequested)
            {
                return;
            }

            _file = file;
            FileError = file.Error;
            FileDetails = file.Error ?? Details(file);
            foreach (var track in file.Streams)
            {
                Tracks.Add(track);
            }

            OnPropertyChanged(nameof(HasSeveralTracks));
            SelectedTrack = Tracks.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
            // Another file was chosen meanwhile, or Cancel
            if (ReferenceEquals(_work, work))
            {
                FileDetails = "Cancelled";
            }
        }
        catch (Exception ex)
        {
            _log.Error("The timecode reader could not open " + path, ex);
            FileError = FileDetails = "The file could not be read: " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_work, work))
            {
                IsProbing = false;
            }
        }
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        try
        {
            var start = FilePath is { } current ? Path.GetDirectoryName(current) : _settings.Current.Timecoder.ReadFolder;
            if (await _pickFile(string.IsNullOrWhiteSpace(start) ? null : start) is { } path)
            {
                await OpenAsync(path);
            }
        }
        catch (Exception ex)
        {
            _log.Warn("The timecode reader file dialog failed", ex);
        }
    }

    [RelayCommand]
    private async Task ReadAsync()
    {
        if (_file is not { } file || SelectedTrack is not { } track || IsBusy)
        {
            return;
        }

        var work = Restart();
        ClearResult();
        IsReading = true;
        Percent = 0;
        Status = "Reading the audio... 0 %";
        var channel = Channel;
        var progress = new Progress<double>(share =>
        {
            if (!work.IsCancellationRequested)
            {
                Percent = Math.Round(share * 100);
                Status = string.Create(CultureInfo.InvariantCulture, $"Reading the audio... {Percent:0} %");
            }
        });
        try
        {
            var outcome = await Task.Run(() => _reader.ReadAsync(file, track, channel, progress, work.Token), CancellationToken.None);
            if (!ReferenceEquals(_work, work))
            {
                // A new file, track or channel took over: this read says nothing more
                return;
            }

            if (outcome.Cancelled || work.IsCancellationRequested)
            {
                Status = "Cancelled";
                return;
            }

            if (outcome.Result is not { } result)
            {
                Status = outcome.Error ?? "The audio could not be read";
                return;
            }

            Show(result, file, track);
            Status = "";
        }
        catch (Exception ex)
        {
            _log.Error("The timecode reader failed on " + file.Path, ex);
            Status = "The audio could not be read: " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_work, work))
            {
                IsReading = false;
            }
        }
    }

    [RelayCommand]
    private void Cancel() => _work?.Cancel();

    partial void OnSelectedTrackChanged(LtcAudioTrack? value)
    {
        StopAndClear();
        OnPropertyChanged(nameof(CanRead));
    }

    partial void OnChannelChanged(LtcChannel value)
    {
        if (_loading)
        {
            return;
        }

        StopAndClear();
        _settings.Update(s => s with { Timecoder = s.Timecoder with { ReadChannel = value } });
    }

    /// <summary>A new choice never mixes with an old result: a running read stops, the result goes.</summary>
    private void StopAndClear()
    {
        if (IsReading)
        {
            _work?.Cancel();
            IsReading = false;
            Status = "";
        }

        ClearResult();
    }

    private CancellationTokenSource Restart()
    {
        _work?.Cancel();
        _work = new CancellationTokenSource();
        return _work;
    }

    private void ClearResult()
    {
        _result = null;
        HasResult = false;
        IsFound = false;
        Segments.Clear();
        CopyStatus = "";
        MoreSegmentsText = "";
    }

    private void Show(LtcReadResult result, LtcFileInfo file, LtcAudioTrack track)
    {
        _result = result;
        var sr = result.SampleRate;
        LevelText = result.PeakDbfs is { } db ? string.Create(CultureInfo.InvariantCulture, $"{db:0.0} dBFS peak") : "Silence";
        IsFound = result.Found;
        if (!result.Found)
        {
            NotFoundText = $"No LTC found on {ChannelLabel(track)}." + (track.IsMono ? "" : " Try the other channel.");
            HasResult = true;
            return;
        }

        var main = result.Segments.FirstOrDefault(s => s.Direction == LtcDirection.Forward) ?? result.Segments[0];
        StartText = result.Start is { } start ? LtcReport.StartText(start) : "Not counted: no forward LTC";
        var first = result.Segments[0];
        var last = result.Segments[^1];
        FirstText = $"{first.First.Format(first.Rate)}  at {LtcReport.Position(first.StartSample, sr)}";
        LastText = $"{last.Last.Format(last.Rate)}  at {LtcReport.Position(last.EndSample, sr)}";
        RateText = LtcReport.RateText(main, sr);
        DropFrameText = main.DropFrame ? "Yes" : "No";
        UserBitsText = main.UserBits.ToString("X8", CultureInfo.InvariantCulture);
        if (file.Declared is not { } declared)
        {
            DeclaredText = "None in the file";
        }
        else
        {
            var difference = result.Start is { } s ? declared.DifferenceFrames(s) : null;
            DeclaredText = $"{declared.Display(main.Rate)}  ({declared.Source})"
                + (difference is { } d ? ",  difference " + LtcReport.DifferenceText(d, main.Rate) : "");
        }

        foreach (var segment in result.Segments)
        {
            Segments.Add(new LtcSegmentRow(
                $"{LtcReport.Position(segment.StartSample, sr)} - {LtcReport.Position(segment.EndSample, sr)}",
                $"{segment.First.Format(segment.Rate)} - {segment.Last.Format(segment.Rate)}",
                segment.Direction.ToString(),
                segment.Frames.ToString("N0", CultureInfo.InvariantCulture),
                LtcReport.RateText(segment, sr),
                LtcReport.EndText(segment.End),
                segment.Direction == LtcDirection.Backward));
        }

        var total = result.Segments.Count + result.MoreSegments;
        SegmentsTitle = total == 1 ? "1 segment" : string.Create(CultureInfo.InvariantCulture, $"{total} segments");
        MoreSegmentsText = result.MoreSegments > 0 ? string.Create(CultureInfo.InvariantCulture, $"and {result.MoreSegments} more (see Copy report for the first {LtcReadResult.MaxSegments})") : "";
        HasResult = true;
    }

    private string ChannelLabel(LtcAudioTrack track) => track.IsMono ? "Mono" : Channel switch
    {
        LtcChannel.Left => "Left",
        LtcChannel.Right => "Right",
        _ => "L+R mix",
    };

    private static string Details(LtcFileInfo file)
    {
        var container = file.Container.Split(',')[0].ToUpperInvariant();
        var length = file.DurationSeconds is { } seconds ? LtcReport.Position(seconds * 1000, 1000) : "unknown length";
        var tracks = file.Streams.Count == 1 ? "1 audio track" : string.Create(CultureInfo.InvariantCulture, $"{file.Streams.Count} audio tracks");
        return $"{container}  ·  {length}  ·  {tracks}";
    }
}
