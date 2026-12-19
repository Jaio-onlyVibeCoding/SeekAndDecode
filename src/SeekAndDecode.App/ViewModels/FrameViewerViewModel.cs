using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Infrastructure.Frames;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Shell;
using PixelSize = SeekAndDecode.Core.Frames.PixelSize;

namespace SeekAndDecode.App.ViewModels;

/// <summary>A file of the list that can be file B.</summary>
public sealed record FrameFileChoice(string Path, string Name, string Folder);

public enum FrameCompareView
{
    SideBySide,
    Difference,
}

/// <summary>What Export frame as PNG writes in compare mode (spec/50).</summary>
public enum FrameExportTarget
{
    A,
    B,
    AAndB,
    SideBySide,
    Difference,
}

public sealed record FrameExportChoice(FrameExportTarget Target, string Label);

/// <summary>
/// The Frame viewer window (spec/50): one window (decision M4b-3), file A and optionally file B, navigation linked by time (decision M4b-10), view modes,
/// zoom (decision M4b-1), Go to, timeline and PNG export. UI thread only.
/// </summary>
public sealed partial class FrameViewerViewModel : ObservableObject, IDisposable
{
    private readonly FrameViewerServices _services;
    private readonly IShellLauncher _shell;
    private readonly IAppLog _log;
    private readonly Func<IReadOnlyList<FrameFileChoice>> _files;
    private int _position;
    private int _renderVersion;
    private bool _scrubbing;
    private bool _updatingSize;
    private string? _folderChosenFor;

    public FrameViewerViewModel(FrameViewerServices services, IShellLauncher shell, IAppLog log, Func<IReadOnlyList<FrameFileChoice>> files)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        A = new FrameSideViewModel(services.Frames, log, "A");
        B = new FrameSideViewModel(services.Frames, log, "B");
        foreach (var side in new[] { A, B })
        {
            side.FrameChanged += (_, _) => OnFrameChanged(side);
            side.IndexChanged += (_, _) => RefreshState();
        }

        A.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FrameSideViewModel.FrameText) or nameof(FrameSideViewModel.TimecodeText))
            {
                RefreshMainLabels();
            }
        };
    }

    public FrameSideViewModel A { get; }

    public FrameSideViewModel B { get; }

    /// <summary>View on list (decision M4b-11): the main window shows the file selected; returns a message when it cannot. Set by the files page.</summary>
    public Func<string, string?>? RevealInList { get; set; }

    [RelayCommand]
    private void ViewOnListA() => ViewOnList(A);

    [RelayCommand]
    private void ViewOnListB() => ViewOnList(B);

    private void ViewOnList(FrameSideViewModel side)
    {
        if (!side.IsOpen || RevealInList is null)
        {
            return;
        }

        try
        {
            if (RevealInList(side.Path) is { } message)
            {
                ExportNotice.Show(message, NoticeKind.Warning);
            }
        }
        catch (Exception ex)
        {
            _log.Error("Frame viewer: View on list failed.", ex);
        }
    }

    /// <summary>Picks a folder for the export, starting in a folder; set by the window (tests set a fake).</summary>
    public Func<string, Task<string?>>? PickFolder { get; set; }

    /// <summary>For tests: everything requested so far has arrived and been drawn.</summary>
    internal async Task WhenIdleAsync()
    {
        await Task.WhenAll(A.WhenIdle, B.WhenIdle, _render, _export);
    }

    private Task _render = Task.CompletedTask;
    private Task _export = Task.CompletedTask;

    public string Title => IsCompare ? $"Frame viewer - {A.Name} vs {B.Name}" : A.IsOpen ? $"Frame viewer - {A.Name}" : "Frame viewer";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IsSideBySideView), nameof(IsDifferenceView), nameof(ShowSingle), nameof(ShowBNavigation), nameof(ExportChoices))]
    public partial bool IsCompare { get; private set; }

    // ---- View modes ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNormal), nameof(IsCheckerboard), nameof(IsAlphaMask))]
    public partial FrameViewMode ViewMode { get; set; }

    partial void OnViewModeChanged(FrameViewMode value) => Rerender();

    public bool IsNormal
    {
        get => ViewMode == FrameViewMode.Normal;
        set
        {
            if (value)
            {
                ViewMode = FrameViewMode.Normal;
            }
        }
    }

    public bool IsCheckerboard
    {
        get => ViewMode == FrameViewMode.AlphaOverCheckerboard;
        set
        {
            if (value && AlphaModesAvailable)
            {
                ViewMode = FrameViewMode.AlphaOverCheckerboard;
            }
        }
    }

    public bool IsAlphaMask
    {
        get => ViewMode == FrameViewMode.AlphaMask;
        set
        {
            if (value && AlphaModesAvailable)
            {
                ViewMode = FrameViewMode.AlphaMask;
            }
        }
    }

    /// <summary>spec/50: only when a stream has alpha; decision M4b-2: also when it is not known.</summary>
    public bool AlphaModesAvailable => A.Info?.AlphaModesAvailable == true || (IsCompare && B.Info?.AlphaModesAvailable == true);

    public string AlphaTip =>
        !AlphaModesAvailable ? FrameViewerTexts.NoAlphaTip
        : A.Info?.HasAlpha is null || (IsCompare && B.Info is { HasAlpha: null }) ? FrameViewerTexts.AlphaNotKnownTip
        : "";

    // ---- Compare ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSideBySideView), nameof(IsDifferenceView), nameof(IsSideBySide), nameof(IsDifference))]
    public partial FrameCompareView CompareView { get; set; }

    partial void OnCompareViewChanged(FrameCompareView value)
    {
        UpdateBSize(reload: true);
        RefreshState();
        Rerender();
    }

    public bool IsSideBySide
    {
        get => CompareView == FrameCompareView.SideBySide;
        set
        {
            if (value)
            {
                CompareView = FrameCompareView.SideBySide;
            }
        }
    }

    public bool IsDifference
    {
        get => CompareView == FrameCompareView.Difference;
        set
        {
            if (value)
            {
                CompareView = FrameCompareView.Difference;
            }
        }
    }

    public bool ShowSingle => !IsCompare;

    public bool IsSideBySideView => IsCompare && CompareView == FrameCompareView.SideBySide;

    public bool IsDifferenceView => IsCompare && CompareView == FrameCompareView.Difference;

    [ObservableProperty]
    public partial Bitmap? DifferenceImage { get; private set; }

    /// <summary>Different frame rates, B scaled for Difference (spec/50).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; private set; } = "";

    public bool HasNotice => Notice.Length > 0;

    /// <summary>Navigation moves both files (spec/50, default); off, each side has its own controls.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkTip))]
    public partial bool IsLinked { get; set; } = true;

    partial void OnIsLinkedChanged(bool value)
    {
        if (value && IsCompare)
        {
            // Linked again: B goes to the moment A shows (decisions M4b-6, M4b-10).
            SyncPositionSide();
            ApplyPosition(FrameAt(Longer, ShownTime(A)), backFill: false);
        }

        RefreshState();
    }

    public string LinkTip => IsLinked
        ? "Linked: the main timeline and the Main controls move both files to the same moment. Click to move them separately."
        : "Separate: each file has its own timeline and controls. Click to link them again: B goes to A's moment.";

    /// <summary>B's own controls: only while not linked (decision M4b-13); linked there is one set, the main controls.</summary>
    public bool ShowBNavigation => IsCompare && !IsLinked;

    /// <summary>
    /// The name of the first controls in a comparison (decision M4b-13): linked "Main (A)" or "Main (B)", the file whose frames they count (the
    /// longer one; A when both last as long); not linked "A".
    /// </summary>
    public string ControlsALabel => IsLinked ? $"Main ({(ReferenceEquals(Longer, B) ? "B" : "A")})" : "A";

    /// <summary>A's buttons and Go to: alone, or both files while linked; grey for an image that has no frames to move through (decision M4b-7).</summary>
    public bool CanUseA => !IsCompare || (IsLinked ? !(A.IsImage && B.IsImage) : !A.IsImage);

    /// <summary>B's own controls work only while not linked (decision M4b-6).</summary>
    public bool CanUseB => IsCompare && !IsLinked && !B.IsImage;

    /// <summary>The main timeline: one file, or both while linked; grey while A and B move separately.</summary>
    public bool CanUseMainTimeline => !IsCompare || IsLinked;

    /// <summary>A's and B's own timelines move their file only while not linked; linked they show where each file is.</summary>
    public bool CanUseSideTimelines => IsCompare && !IsLinked;

    public string ImageNoTimeline => FrameViewerTexts.ImageNoTimeline;

    /// <summary>The frame label of the main controls: A's, or while linked the shared position of the longer file (decision M4b-5).</summary>
    [ObservableProperty]
    public partial string MainFrameText { get; private set; } = "";

    [ObservableProperty]
    public partial string MainTimecodeText { get; private set; } = "";

    /// <summary>The file with the longer duration: the main timeline in a comparison covers it.</summary>
    private FrameSideViewModel Longer => IsCompare && B.Duration > A.Duration ? B : A;

    private void RefreshMainLabels()
    {
        if (IsCompare && IsLinked && A.IsOpen)
        {
            var total = Math.Max(A.Count, B.Count);
            var complete = A.Index.IsComplete && B.Index.IsComplete;
            MainFrameText = FrameViewerTexts.FrameLabel(_position + 1, null, complete ? total : null, complete ? null : total);
            MainTimecodeText = Timecode.Format(PositionTime(_position));
            return;
        }

        MainFrameText = A.FrameText;
        MainTimecodeText = A.TimecodeText;
    }

    /// <summary>Seconds from the start of the longer file at a linked position.</summary>
    private double PositionTime(int position) => TimeIn(Longer, position);

    /// <summary>The file whose frames <see cref="_position"/> counts: the longer one, known only once both durations are.</summary>
    private FrameSideViewModel? _positionSide;

    private static double TimeIn(FrameSideViewModel side, int frame) =>
        frame < side.Index.Count ? side.Index.TimecodeOf(frame) : frame / (side.Info?.FrameRate ?? 25);

    /// <summary>The frame of a file on screen at seconds from its start; an estimate past the part indexed so far.</summary>
    private static int FrameAt(FrameSideViewModel side, double seconds) =>
        LinkedFrames.AtTime(seconds, side.Index, side.Duration).Frame ?? (int)Math.Floor((Math.Max(0, seconds) * (side.Info?.FrameRate ?? 25)) + 1e-6);

    /// <summary>The longer file changed (B's duration became known): the same moment, counted in the frames of the new one.</summary>
    private void SyncPositionSide()
    {
        var longer = Longer;
        if (_positionSide is { } old && !ReferenceEquals(old, longer) && old.IsOpen)
        {
            _position = FrameAt(longer, TimeIn(old, _position));
        }

        _positionSide = longer;
    }

    /// <summary>Seconds of the frame a side shows now, from its first frame.</summary>
    private static double ShownTime(FrameSideViewModel side) =>
        side.Frame is { } frame ? Math.Max(0, frame.Time - side.FirstTime) : TimeIn(side, side.Current);

    // ---- Zoom ----

    [ObservableProperty]
    public partial FrameZoom Zoom { get; set; } = FrameZoom.Fit;

    [RelayCommand]
    private void Fit() => Zoom = FrameZoom.Fit;

    [RelayCommand]
    private void OneToOne() => Zoom = FrameZoom.OneToOne;

    // ---- Full screen ----

    [ObservableProperty]
    public partial bool IsFullScreen { get; set; }

    [RelayCommand]
    private void ToggleFullScreen() => IsFullScreen = !IsFullScreen;

    // ---- Navigation ----

    public bool CanGoLast => A.CanGoLast && (!IsCompare || !IsLinked || B.CanGoLast);

    public string LastTip => CanGoLast ? "Last frame (End)" : "Last frame: available when all the frames have been counted";

    public bool CanGoLastB => B.CanGoLast;

    [RelayCommand]
    private void First() => Step(FrameStep.First);

    [RelayCommand]
    private void Previous() => Step(FrameStep.Previous);

    [RelayCommand]
    private void Next() => Step(FrameStep.Next);

    [RelayCommand]
    private void Last()
    {
        if (CanGoLast)
        {
            Step(FrameStep.Last);
        }
    }

    [RelayCommand]
    private void FirstB() => StepSide(B, FrameStep.First);

    [RelayCommand]
    private void PreviousB() => StepSide(B, FrameStep.Previous);

    [RelayCommand]
    private void NextB() => StepSide(B, FrameStep.Next);

    [RelayCommand]
    private void LastB()
    {
        if (B.CanGoLast)
        {
            StepSide(B, FrameStep.Last);
        }
    }

    /// <summary>The buttons and keys of the main controls: A alone, or both when linked.</summary>
    public void Step(FrameStep step)
    {
        if (!A.IsOpen)
        {
            return;
        }

        if (IsCompare && IsLinked)
        {
            ApplyPosition(LinkedFrames.Step(step, _position, Longer.Count, 0, 0), backFill: step == FrameStep.Previous);
            return;
        }

        StepSide(A, step);
    }

    private static void StepSide(FrameSideViewModel side, FrameStep step)
    {
        if (!side.IsOpen || side.Source is null)
        {
            return;
        }

        if (!side.IsExact && side.Frame is not null && step is FrameStep.Next or FrameStep.Previous)
        {
            // The number is an estimate: step by the frames themselves (decision M4b-4).
            side.StepByTime(step == FrameStep.Next ? 1 : -1);
            return;
        }

        side.ShowFrame(FrameStepper.Target(step, side.Current, side.Count), backFill: step == FrameStep.Previous);
    }

    /// <summary>
    /// Linked A/B (decisions M4b-6, M4b-10): the position is a frame of the longer file and both files show the same moment, up to the end of
    /// the longer one; a file that ends earlier stays on its last frame and says so (an image says nothing: it has one frame).
    /// </summary>
    private void ApplyPosition(int position, bool backFill)
    {
        SyncPositionSide();
        _position = Math.Clamp(position, 0, LastLinkedPosition);
        var seconds = PositionTime(_position);
        foreach (var side in new[] { A, B })
        {
            if (!side.IsOpen || side.Source is null)
            {
                continue;
            }

            if (side.IsImage)
            {
                side.StateText = "";
                if (side.Frame is null)
                {
                    side.ShowFrame(0, backFill: false);
                }

                continue;
            }

            var at = ReferenceEquals(side, Longer) ? new TimedSide(_position, false) : LinkedFrames.AtTime(seconds, side.Index, side.Duration);
            if (at.Frame is { } frame)
            {
                if (frame != side.Current || side.Frame is null || !side.IsExact || side.IsPreview)
                {
                    side.ShowFrame(frame, backFill);
                }
            }
            else
            {
                side.ShowTime(side.FirstTime + seconds, exact: true, backFill);
            }

            side.StateText = at.Ended ? FrameViewerTexts.EndOfFile : "";
        }

        if (!_scrubbing)
        {
            TimelineValue = Math.Clamp(seconds, 0, TimelineMaximum);
        }

        RefreshMainLabels();
    }

    private int LastLinkedPosition => Math.Max(0, Longer.Count - 1);

    // ---- Go to ----

    [ObservableProperty]
    public partial string GoToText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoToTip))]
    public partial bool GoToInvalid { get; private set; }

    public string GoToTip => GoToInvalid ? GoToParser.InvalidTip : FrameViewerTexts.GoToTip;

    public string GoToTipB => GoToInvalidB ? GoToParser.InvalidTip : FrameViewerTexts.GoToTip;

    partial void OnGoToTextChanged(string value) => GoToInvalid = false;

    [ObservableProperty]
    public partial string GoToTextB { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoToTipB))]
    public partial bool GoToInvalidB { get; private set; }

    partial void OnGoToTextBChanged(string value) => GoToInvalidB = false;

    [RelayCommand]
    private void GoTo()
    {
        var target = GoToParser.Parse(GoToText);
        GoToInvalid = !target.IsValid;
        if (target.IsValid)
        {
            // Understood: the box empties for the next value (decision M4b-14); text not understood stays to be corrected.
            GoToText = "";
        }

        if (!target.IsValid || !A.IsOpen || !CanUseA)
        {
            return;
        }

        if (IsCompare && IsLinked)
        {
            // Frame numbers and times run over the longer file (decision M4b-5).
            var frame = target.Kind == GoToKind.Frame
                ? (int)Math.Min(LastLinkedPosition, Math.Max(1, target.FrameNumber) - 1)
                : GoToParser.Resolve(target, Longer.Index) ?? Estimate(Longer, target);
            ApplyPosition(frame, backFill: false);
            return;
        }

        GoToSide(A, target);
    }

    [RelayCommand]
    private void GoToB()
    {
        var target = GoToParser.Parse(GoToTextB);
        GoToInvalidB = !target.IsValid;
        if (target.IsValid)
        {
            GoToTextB = "";
        }

        if (target.IsValid && CanUseB)
        {
            GoToSide(B, target);
        }
    }

    private static void GoToSide(FrameSideViewModel side, GoToTarget target)
    {
        if (GoToParser.Resolve(target, side.Index) is { } frame)
        {
            side.ShowFrame(frame, backFill: false);
        }
        else if (target.Kind == GoToKind.Frame)
        {
            side.ShowFrame((int)Math.Min(int.MaxValue - 1, Math.Max(1, target.FrameNumber) - 1), backFill: false);
        }
        else
        {
            side.ShowTime(side.FirstTime + target.Seconds, exact: true, backFill: false);
        }
    }

    private static int Estimate(FrameSideViewModel side, GoToTarget target) =>
        target.Kind == GoToKind.Frame
            ? (int)Math.Min(int.MaxValue - 1, Math.Max(1, target.FrameNumber) - 1)
            : (int)Math.Round(target.Seconds * (side.Info?.FrameRate ?? 25));

    // ---- Timeline ----

    [ObservableProperty]
    public partial double TimelineMaximum { get; private set; } = 1;

    [ObservableProperty]
    public partial double TimelineValue { get; set; }

    /// <summary>The timecode under the cursor while dragging.</summary>
    [ObservableProperty]
    public partial string ScrubText { get; private set; } = "";

    /// <summary>The timeline being dragged: the main one (null side) or A's or B's own.</summary>
    private FrameSideViewModel? _scrubbingSide;

    public void BeginScrub() => _scrubbing = true;

    /// <summary>Dragging the main timeline: a fast approximate frame (spec/50); while linked both files.</summary>
    public void Scrub(double seconds)
    {
        if (!A.IsOpen || !CanUseMainTimeline)
        {
            return;
        }

        _scrubbing = true;
        ScrubText = Timecode.Format(seconds);
        if (IsCompare && IsLinked)
        {
            Preview(A, Math.Min(seconds, A.Duration));
            Preview(B, Math.Min(seconds, B.Duration));
            return;
        }

        Preview(A, seconds);
    }

    private static void Preview(FrameSideViewModel side, double seconds)
    {
        if (!side.IsImage)
        {
            side.ShowPreview(side.FirstTime + seconds);
        }
    }

    /// <summary>Released or clicked: the exact frame shown at that time.</summary>
    public void CommitTimeline(double seconds)
    {
        _scrubbing = false;
        ScrubText = "";
        if (!A.IsOpen || !CanUseMainTimeline)
        {
            return;
        }

        A.EndPreview();
        B.EndPreview();
        if (IsCompare && IsLinked)
        {
            SyncPositionSide();
            ApplyPosition(FrameAt(Longer, seconds), backFill: false);
            return;
        }

        A.ShowTime(A.FirstTime + seconds, exact: true, backFill: false);
    }

    /// <summary>A's or B's own timeline, while not linked (decision M4b-6).</summary>
    public void BeginScrubSide(FrameSideViewModel side) => _scrubbingSide = side;

    public void ScrubSide(FrameSideViewModel side, double seconds)
    {
        ArgumentNullException.ThrowIfNull(side);
        if (!CanUseSideTimelines || !side.IsOpen || side.IsImage)
        {
            return;
        }

        _scrubbingSide = side;
        ScrubText = Timecode.Format(seconds);
        side.ShowPreview(side.FirstTime + seconds);
    }

    public void CommitSide(FrameSideViewModel side, double seconds)
    {
        ArgumentNullException.ThrowIfNull(side);
        _scrubbingSide = null;
        ScrubText = "";
        if (!CanUseSideTimelines || !side.IsOpen || side.IsImage)
        {
            return;
        }

        side.EndPreview();
        side.ShowTime(side.FirstTime + seconds, exact: true, backFill: false);
    }
    // ---- Opening files ----

    /// <summary>Inspect frames on a row (decision M4b-3): file A changes, the frame number and the view mode stay.</summary>
    public Task OpenAsync(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var keep = A.IsOpen && A.Frame is not null ? A.Current + 1 : (int?)null;
        IsPickingB = false;
        var task = A.OpenAsync(path, keep);
        _position = keep is { } k ? k - 1 : 0;
        _positionSide = null;
        RefreshState();
        _ = AfterAOpenedAsync(task);
        return task;
    }

    /// <summary>Compare frames with two checked files: A and B from their first frames.</summary>
    public Task OpenCompareAsync(string pathA, string pathB)
    {
        IsPickingB = false;
        IsLinked = true;
        _position = 0;
        _positionSide = null;
        var a = A.OpenAsync(pathA, null);
        _ = AfterAOpenedAsync(a);
        var b = OpenBCoreAsync(pathB, null);
        return Task.WhenAll(a, b);
    }

    private Task OpenBCoreAsync(string path, double? startSeconds)
    {
        IsCompare = true;
        var task = B.OpenAsync(path, null, startSeconds);
        _ = AfterBOpenedAsync(task);
        RefreshState();
        return task;
    }

    /// <summary>B follows the size of A in Difference: a new A may have another size (and B may have opened first).</summary>
    private async Task AfterAOpenedAsync(Task opened)
    {
        try
        {
            await opened;
        }
        catch (Exception ex)
        {
            _log.Warn($"Frame viewer: opening file A failed: {ex.Message}");
        }

        UpdateBSize(reload: true);
    }

    private async Task AfterBOpenedAsync(Task opened)
    {
        try
        {
            await opened;
        }
        catch (Exception ex)
        {
            _log.Warn($"Frame viewer: opening file B failed: {ex.Message}");
        }

        UpdateBSize(reload: true);
        RefreshState();
        if (IsCompare && IsLinked && B.Source is not null)
        {
            ApplyPosition(_position, backFill: false);
        }
    }

    [ObservableProperty]
    public partial bool IsPickingB { get; set; }

    [ObservableProperty]
    public partial string PickFilter { get; set; } = "";

    partial void OnPickFilterChanged(string value) => RefreshChoices();

    public ObservableCollection<FrameFileChoice> PickChoices { get; } = [];

    [ObservableProperty]
    public partial bool HasNoChoices { get; private set; }

    [RelayCommand]
    private void OpenFileB()
    {
        PickFilter = "";
        RefreshChoices();
        IsPickingB = true;
        IsExportOpen = false;
    }

    [RelayCommand]
    private void CancelPickB() => IsPickingB = false;

    [RelayCommand]
    private Task PickB(FrameFileChoice? choice)
    {
        IsPickingB = false;
        if (choice is null)
        {
            return Task.CompletedTask;
        }

        IsLinked = true;
        // B opens at the moment A shows (decision M4b-10); the position stays A's frame until B's duration says which file is longer.
        _position = A.Current;
        _positionSide = A;
        return OpenBCoreAsync(choice.Path, ShownTime(A));
    }

    [RelayCommand]
    private void CloseB()
    {
        B.Close();
        IsCompare = false;
        _renderVersion++;
        var oldDifference = DifferenceImage;
        DifferenceImage = null;
        oldDifference?.Dispose();
        A.StateText = "";
        RefreshState();
        Rerender();
    }

    private void RefreshChoices()
    {
        PickChoices.Clear();
        var filter = PickFilter.Trim();
        foreach (var choice in _files())
        {
            if (string.Equals(choice.Path, A.Path, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (filter.Length == 0 || choice.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                PickChoices.Add(choice);
            }
        }

        HasNoChoices = PickChoices.Count == 0;
    }

    // ---- Rendering ----

    private void OnFrameChanged(FrameSideViewModel side)
    {
        // Linked, the main timeline follows the shared position (ApplyPosition); otherwise A.
        if (side == A && !_scrubbing && !(IsCompare && IsLinked) && A.Frame is { } frame)
        {
            TimelineValue = Math.Clamp(frame.Time - A.FirstTime, 0, TimelineMaximum);
        }

        if (side != _scrubbingSide && side.Frame is { } own)
        {
            side.TimelineValue = Math.Clamp(own.Time - side.FirstTime, 0, side.TimelineMaximum);
        }

        RefreshState();
        Rerender();
    }

    /// <summary>Draws again: each side with the view mode, or the difference. Off the UI thread; an older render never overwrites a newer one.</summary>
    private void Rerender()
    {
        var version = ++_renderVersion;
        var mode = ViewMode;
        var frameA = A.Frame;
        var frameB = IsCompare ? B.Frame : null;
        var difference = IsDifferenceView;
        _render = RenderAsync(version, mode, frameA, frameB, difference);
    }

    private async Task RenderAsync(int version, FrameViewMode mode, DecodedFrame? frameA, DecodedFrame? frameB, bool difference)
    {
        try
        {
            var imageA = frameA is null ? null : await Task.Run(() => FrameSideViewModel.Render(frameA, mode));
            var imageB = frameB is null || difference ? null : await Task.Run(() => FrameSideViewModel.Render(frameB, mode));
            var diff = difference && frameA is not null && frameB is not null && frameA.Size == frameB.Size
                ? await Task.Run(() => FrameSideViewModel.RenderDifference(frameA, frameB, mode))
                : null;
            if (version != _renderVersion)
            {
                imageA?.Dispose();
                imageB?.Dispose();
                diff?.Dispose();
                return;
            }

            A.SetImage(imageA);
            B.SetImage(imageB);
            var old = DifferenceImage;
            DifferenceImage = diff;
            old?.Dispose();
        }
        catch (Exception ex)
        {
            _log.Error("Frame viewer: drawing a frame failed.", ex);
        }
    }

    private void UpdateBSize(bool reload)
    {
        if (!B.IsOpen || B.Source is null || (IsDifferenceView && A.Source is null))
        {
            return;
        }

        var size = IsDifferenceView ? A.DisplaySize : B.DisplaySize;
        if (size == B.RequestSize)
        {
            return;
        }

        B.RequestSize = size;
        if (reload && B.Frame is not null)
        {
            B.ShowFrame(B.Current, backFill: false);
        }
    }

    private void RefreshState()
    {
        var longest = IsCompare ? Math.Max(A.Duration, B.Duration) : A.Duration;
        TimelineMaximum = Math.Max(0.001, longest);
        A.TimelineMaximum = Math.Max(0.001, A.Duration);
        B.TimelineMaximum = Math.Max(0.001, B.Duration);
        if (IsCompare && IsLinked)
        {
            SyncPositionSide();
        }

        if (IsCompare && IsLinked && !_scrubbing)
        {
            TimelineValue = Math.Clamp(PositionTime(_position), 0, TimelineMaximum);
        }

        var notices = new List<string>();
        if (IsCompare && B.Info is not null && A.Info is not null)
        {
            if (FrameViewerTexts.FrameRateWarning(A.Info.FrameRate, B.Info.FrameRate) is { } rates)
            {
                notices.Add(rates);
            }

            if (IsDifferenceView && FrameViewerTexts.ScaledNotice(A.DisplaySize, B.DisplaySize) is { } scaled)
            {
                notices.Add(scaled);
            }
        }

        Notice = string.Join("   ", notices);
        // Only once the file is open: while it opens nothing is known about its alpha yet.
        if (A.Source is not null && !AlphaModesAvailable && ViewMode != FrameViewMode.Normal)
        {
            ViewMode = FrameViewMode.Normal;
        }

        OnPropertyChanged(nameof(AlphaModesAvailable));
        OnPropertyChanged(nameof(AlphaTip));
        OnPropertyChanged(nameof(CanGoLast));
        OnPropertyChanged(nameof(LastTip));
        OnPropertyChanged(nameof(CanGoLastB));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ExportChoices));
        OnPropertyChanged(nameof(CanUseA));
        OnPropertyChanged(nameof(CanUseB));
        OnPropertyChanged(nameof(CanUseMainTimeline));
        OnPropertyChanged(nameof(CanUseSideTimelines));
        OnPropertyChanged(nameof(ShowBNavigation));
        OnPropertyChanged(nameof(ControlsALabel));
        RefreshMainLabels();
    }

    // ---- Export ----

    [ObservableProperty]
    public partial bool IsExportOpen { get; set; }

    [ObservableProperty]
    public partial string ExportFolder { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExportProblem))]
    public partial string ExportProblem { get; private set; } = "";

    public bool HasExportProblem => ExportProblem.Length > 0;

    public IReadOnlyList<FrameExportChoice> ExportChoices => IsCompare
        ?
        [
            new(FrameExportTarget.A, "A: " + A.Name),
            new(FrameExportTarget.B, "B: " + B.Name),
            new(FrameExportTarget.AAndB, "A and B (two files)"),
            new(FrameExportTarget.SideBySide, "Side by side (one file)"),
            new(FrameExportTarget.Difference, "Difference (one file)"),
        ]
        : [new(FrameExportTarget.A, A.Name)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseCustomSize))]
    public partial FrameExportChoice? SelectedExport { get; set; }

    partial void OnSelectedExportChanged(FrameExportChoice? value) => ResetExportSize();

    /// <summary>Two separate files keep each its own size: the custom size is for one file.</summary>
    public bool CanUseCustomSize => SelectedExport?.Target != FrameExportTarget.AAndB;

    [ObservableProperty]
    public partial bool UseCustomSize { get; set; }

    [ObservableProperty]
    public partial decimal? ExportWidth { get; set; }

    [ObservableProperty]
    public partial decimal? ExportHeight { get; set; }

    [ObservableProperty]
    public partial string ExportSourceSizeText { get; private set; } = "";

    partial void OnExportWidthChanged(decimal? value)
    {
        if (_updatingSize || value is null)
        {
            return;
        }

        var size = LockedAspect.FromWidth(ExportBaseSize(), (int)value.Value);
        SetExportSize(size, keepWidth: true);
    }

    partial void OnExportHeightChanged(decimal? value)
    {
        if (_updatingSize || value is null)
        {
            return;
        }

        var size = LockedAspect.FromHeight(ExportBaseSize(), (int)value.Value);
        SetExportSize(size, keepWidth: false);
    }

    private void SetExportSize(PixelSize size, bool keepWidth)
    {
        _updatingSize = true;
        try
        {
            if (keepWidth)
            {
                ExportHeight = size.Height;
            }
            else
            {
                ExportWidth = size.Width;
            }
        }
        finally
        {
            _updatingSize = false;
        }
    }

    [ObservableProperty]
    public partial bool IsExporting { get; private set; }

    public TimedNotice ExportNotice { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastExport))]
    public partial string LastExportFile { get; private set; } = "";

    public bool HasLastExport => LastExportFile.Length > 0;

    private PixelSize ExportBaseSize() => SelectedExport?.Target switch
    {
        FrameExportTarget.B => B.DisplaySize,
        FrameExportTarget.SideBySide => FrameExport.SideBySideSize(A.DisplaySize, B.DisplaySize),
        _ => A.DisplaySize,
    };

    [RelayCommand]
    private void ResetExportSize()
    {
        var size = ExportBaseSize();
        _updatingSize = true;
        try
        {
            ExportWidth = size.Width;
            ExportHeight = size.Height;
        }
        finally
        {
            _updatingSize = false;
        }

        ExportSourceSizeText = $"Source size {size}";
    }

    [RelayCommand]
    private async Task OpenExport()
    {
        if (!A.IsOpen || A.Frame is null)
        {
            return;
        }

        IsPickingB = false;
        // spec/50: the source folder by default; a folder chosen with Browse is kept while the same file is open. No disk access here: a share may be slow.
        if (!string.Equals(_folderChosenFor, A.Path, StringComparison.OrdinalIgnoreCase))
        {
            ExportFolder = Path.GetDirectoryName(A.Path) ?? "";
        }

        SelectedExport = ExportChoices.FirstOrDefault(c => c.Target == (IsCompare ? FrameExportTarget.SideBySide : FrameExportTarget.A)) ?? ExportChoices[0];
        ResetExportSize();
        IsExportOpen = true;
        await CheckFolderAsync();
    }

    [RelayCommand]
    private void CancelExport() => IsExportOpen = false;

    [RelayCommand]
    private async Task BrowseExportFolder()
    {
        if (PickFolder is null)
        {
            return;
        }

        var folder = await PickFolder(ExportFolder);
        if (!string.IsNullOrEmpty(folder))
        {
            ExportFolder = folder;
            _folderChosenFor = A.Path;
            await CheckFolderAsync();
        }
    }

    private async Task<bool> CheckFolderAsync()
    {
        var ok = await _services.Exporter.CanWriteAsync(ExportFolder, CancellationToken.None);
        ExportProblem = ok ? "" : "This folder cannot be written to. Choose another folder.";
        return ok;
    }

    [RelayCommand]
    private Task Export()
    {
        _export = ExportCoreAsync();
        return _export;
    }

    private async Task ExportCoreAsync()
    {
        if (IsExporting || A.Frame is not { } frameA || A.Source is null || SelectedExport is not { } choice)
        {
            return;
        }

        IsExporting = true;
        try
        {
            if (!await CheckFolderAsync())
            {
                return;
            }

            var size = UseCustomSize && CanUseCustomSize && ExportWidth is { } w && ExportHeight is { } h ? new PixelSize((int)w, (int)h) : (PixelSize?)null;
            var sideA = new FrameExportSide(A.Path, A.Source.Info, A.NumberOf(frameA), frameA.Time, frameA.Seek);
            var sideB = IsCompare && B.Frame is { } frameB && B.Source is not null ? new FrameExportSide(B.Path, B.Source.Info, B.NumberOf(frameB), frameB.Time, frameB.Seek) : null;
            var requests = choice.Target switch
            {
                FrameExportTarget.B when sideB is not null => [new FrameExportRequest(FrameExportKind.OneFile, sideB, null, ExportFolder, size)],
                FrameExportTarget.AAndB when sideB is not null =>
                    [new FrameExportRequest(FrameExportKind.OneFile, sideA, null, ExportFolder, null), new FrameExportRequest(FrameExportKind.OneFile, sideB, null, ExportFolder, null)],
                FrameExportTarget.SideBySide when sideB is not null => [new FrameExportRequest(FrameExportKind.SideBySide, sideA, sideB, ExportFolder, size)],
                FrameExportTarget.Difference when sideB is not null => [new FrameExportRequest(FrameExportKind.Difference, sideA, sideB, ExportFolder, size)],
                _ => new List<FrameExportRequest> { new(FrameExportKind.OneFile, sideA, null, ExportFolder, size) },
            };

            // Alpha mask exports what it shows: the alpha as grey (decision M4b-15); the other view modes export the file itself.
            var mask = ViewMode == FrameViewMode.AlphaMask;
            var written = new List<string>();
            foreach (var request in requests)
            {
                var result = await _services.Exporter.ExportAsync(request with { AlphaMask = mask }, CancellationToken.None);
                if (!result.Succeeded)
                {
                    ExportNotice.Show("Export failed: " + result.Error, NoticeKind.Error);
                    return;
                }

                written.Add(result.File!);
            }

            LastExportFile = written[^1];
            IsExportOpen = false;
            ExportNotice.Show("Saved " + string.Join(" and ", written.Select(Path.GetFileName)), NoticeKind.Success);
        }
        catch (Exception ex)
        {
            _log.Error("Frame viewer: export failed.", ex);
            ExportNotice.Show("Export failed: " + ex.Message, NoticeKind.Error);
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    private void OpenExportFolder()
    {
        if (HasLastExport)
        {
            _shell.ShowFileInExplorer(LastExportFile);
        }
    }

    /// <summary>Esc: closes a panel, then leaves full screen.</summary>
    public bool Escape()
    {
        if (IsPickingB)
        {
            IsPickingB = false;
            return true;
        }

        if (IsExportOpen)
        {
            IsExportOpen = false;
            return true;
        }

        if (IsFullScreen)
        {
            IsFullScreen = false;
            return true;
        }

        return false;
    }

    /// <summary>The window closed: files close and their ffmpeg processes end.</summary>
    public void CloseFiles()
    {
        _renderVersion++;
        A.Close();
        B.Close();
        IsCompare = false;
        IsPickingB = false;
        IsExportOpen = false;
        IsFullScreen = false;
        Zoom = FrameZoom.Fit;
        var old = DifferenceImage;
        DifferenceImage = null;
        old?.Dispose();
    }

    public void Dispose()
    {
        CloseFiles();
        A.Dispose();
        B.Dispose();
    }
}
