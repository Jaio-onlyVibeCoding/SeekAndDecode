using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// "Preview in player" (spec/59, decision M5f-3): the bundled mpv plays the kept parts in order straight from the source through an EDL; nothing
/// is rendered. Joins play as plain cuts. Always the bundled mpv: only mpv reads an EDL.
/// </summary>
public sealed partial class CutterPageViewModel
{
    public const string PreviewNotFound = "The file is not there any more: it may have been moved or deleted.";
    public const string PreviewFailed = "mpv could not start: see the log for the reason.";

    private IShellLauncher? _shell;
    private Func<ToolAvailability>? _availableTools;

    [ObservableProperty]
    public partial bool CanPreview { get; private set; }

    [ObservableProperty]
    public partial string PreviewTip { get; private set; } = CutterPage.PreviewTip;

    /// <summary>mpv is starting: on a slow share this can take a while (spec/20 busy feedback).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviewState))]
    public partial bool IsPreviewOpening { get; private set; }

    /// <summary>Why the last preview did not open; empty when it did.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviewState))]
    public partial string PreviewProblem { get; private set; } = "";

    public bool HasPreviewState => IsPreviewOpening || PreviewProblem.Length > 0;

    /// <summary>Set by the main window: the launcher and what is installed (the bundled mpv).</summary>
    public void UsePlayer(IShellLauncher shell, Func<ToolAvailability> availableTools)
    {
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _availableTools = availableTools ?? throw new ArgumentNullException(nameof(availableTools));
        RefreshPreview();
    }

    /// <summary>The bundled mpv was found or prepared meanwhile.</summary>
    public void PlayerChanged() => RefreshPreview();

    private void RefreshPreview()
    {
        var mpv = _availableTools?.Invoke();
        if (_shell is null || mpv is null)
        {
            (CanPreview, PreviewTip) = (false, "The player mpv is not available: see Diagnostics");
        }
        else if (SourceForJobs is null)
        {
            (CanPreview, PreviewTip) = (false, HasFile ? (FileState.Length > 0 ? FileState : WaitingText) : OpenFirst);
        }
        else if (_timeline is not { Entries.Count: > 0 })
        {
            (CanPreview, PreviewTip) = (false, CutTimelineBuilder.NoPart);
        }
        else if (mpv.BundledPlayerPath is null)
        {
            (CanPreview, PreviewTip) = (false, mpv.ToolsPreparing ? "The player mpv is still being prepared" : "The player mpv is not available: see Diagnostics");
        }
        else
        {
            (CanPreview, PreviewTip) = (!IsPreviewOpening, CutterPage.PreviewTip);
        }
    }

    [RelayCommand]
    private async Task PreviewAsync()
    {
        RefreshPreview();
        if (!CanPreview || _shell is not { } shell || _availableTools?.Invoke() is not { BundledPlayerPath: { } mpv } tools
            || SourceForJobs is not { } source || _timeline is not { } timeline)
        {
            return;
        }

        // mpv's EDL reads the file's own timestamps: a video's first frame time, or the start of a sound file
        var start = source.Kind == MediaKind.Video ? source.SeekOffset + _videoStartTime : 0;
        var url = CutterPage.PreviewUrl(source.Path, timeline.Entries.Select(e => (e.Seek + start, e.Length)));
        var arguments = new PlayerCommand(mpv, ExternalActions.BundledPlayerName, true, default) { AudioPicture = tools.PlayerAudioPicture }
            .ArgumentsFor(url, source.Kind);
        IsPreviewOpening = true;
        PreviewProblem = "";
        RefreshPreview();
        try
        {
            var result = await Task.Run(() => shell.OpenFileInPlayer(mpv, arguments, source.Path)).ConfigureAwait(true);
            PreviewProblem = result switch
            {
                LaunchResult.NotFound => PreviewNotFound,
                LaunchResult.Failed => PreviewFailed,
                _ => "",
            };
        }
        catch (Exception ex)
        {
            _log.Warn("The Cutter preview could not start mpv", ex);
            PreviewProblem = PreviewFailed;
        }
        finally
        {
            IsPreviewOpening = false;
            RefreshPreview();
        }
    }
}
