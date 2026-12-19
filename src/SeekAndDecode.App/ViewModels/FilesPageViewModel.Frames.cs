using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>Opening the Frame viewer from the list (spec/50): the row icon and right click item, and the toolbar with the functions.</summary>
#pragma warning disable CA1001 // See the main file: this view model lives as long as the app
public sealed partial class FilesPageViewModel
#pragma warning restore CA1001
{
    private FrameViewerViewModel? _frameViewer;

    /// <summary>The one Frame viewer (decision M4b-3), created the first time it is opened.</summary>
    public FrameViewerViewModel? FrameViewer => _frameViewer;

    /// <summary>The toolbar with the functions: exactly two checked video or image files. (No Inspect frames there: user 2026-11-14,
    /// one file is inspected from its row icon or the right click.)</summary>
    [ObservableProperty]
    public partial bool CanCompareChecked { get; private set; }

    [ObservableProperty]
    public partial string CompareCheckedTip { get; private set; } = FrameViewerTexts.CheckTwoTip;

    public static string InspectRowTip => FrameViewerTexts.InspectTip;

    private void RefreshCheckedFrames()
    {
        // Three are enough to know that it is neither one nor two.
        var kinds = _list.CheckedCount is > 0 and <= 2 ? CheckedShownFiles.Take(3).Select(f => f.EffectiveKind).ToList() : [];
        var compare = FrameViewerTexts.CompareChecked(kinds);
        CanCompareChecked = compare.IsEnabled && _services.Frames is not null;
        CompareCheckedTip = compare.Tip;
    }

    [RelayCommand]
    private void InspectRowFrames(FileRowViewModel? row)
    {
        if (row?.Node is FileNode file && FrameViewerTexts.Row(file.EffectiveKind).IsEnabled)
        {
            OpenViewer(viewer => viewer.OpenAsync(file.Path));
        }
    }

    [RelayCommand]
    private void CompareChecked()
    {
        var files = CheckedShownFiles.Take(3).ToList();
        if (FrameViewerTexts.CompareChecked([.. files.Select(f => f.EffectiveKind)]).IsEnabled)
        {
            OpenViewer(viewer => viewer.OpenCompareAsync(files[0].Path, files[1].Path));
        }
    }

    private void OpenViewer(Func<FrameViewerViewModel, Task> open)
    {
        if (_services.Frames is not { } frames)
        {
            return;
        }

        var viewer = _frameViewer ??= new FrameViewerViewModel(frames, _services.Shell, _log, FrameChoices) { PickFolder = start => _services.Picker.PickExportFolderAsync(start, frames.Presenter.Window), RevealInList = RevealInList };
        try
        {
            frames.Presenter.Show(viewer);
            _ = ObserveAsync(open(viewer));
        }
        catch (Exception ex)
        {
            _log.Error("The Frame viewer could not be opened.", ex);
        }
    }

    private async Task ObserveAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception ex)
        {
            _log.Error("Frame viewer: opening a file failed.", ex);
        }
    }

    /// <summary>View on list asked the list to show a row: the view scrolls to it and gives it the focus.</summary>
    public event EventHandler? RowRevealed;

    /// <summary>
    /// View on list A/B (decision M4b-11): the main window comes to the front with the file selected, not checked. Closed folders and
    /// sections around it open; a filter or search that hides it stays, with a message. Returns a message for the viewer when the file is gone.
    /// </summary>
    internal string? RevealInList(string path)
    {
        var file = _list.Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
        if (file is null)
        {
            return FrameViewerTexts.NotInList;
        }

        _services.Frames?.Presenter.ShowMainWindow();
        for (var folder = file.Parent; folder is not null; folder = folder.Parent)
        {
            if (!folder.IsExpanded)
            {
                MediaList.SetExpanded(folder, true);
            }
        }

        RefreshRows();
        var row = Rows.FirstOrDefault(r => ReferenceEquals(r.Node, file));
        if (row is null)
        {
            // By group: the section holding it may be closed.
            foreach (var section in Rows.Where(r => r.Node is GroupNode { IsExpanded: false } && _list.FilesOf(r.Row).Contains(file)).ToList())
            {
                MediaList.SetExpanded((GroupNode)section.Node, true);
            }

            RefreshRows();
            row = Rows.FirstOrDefault(r => ReferenceEquals(r.Node, file));
        }

        if (row is null)
        {
            Notice.Show(FrameViewerTexts.HiddenInList(file.Name), NoticeKind.Warning);
            return null;
        }

        SelectedRow = row;
        RowRevealed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    /// <summary>The files shown in the list that can be file B: video and images.</summary>
    private IReadOnlyList<FrameFileChoice> FrameChoices() =>
    [
        .. _list.ScopeFiles.Where(f => f.EffectiveKind != MediaKind.Audio)
            .Select(f => new FrameFileChoice(f.Path, f.Name, Path.GetDirectoryName(f.Path) ?? "")),
    ];
}
