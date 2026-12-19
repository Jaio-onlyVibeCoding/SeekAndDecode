using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// The Files page and the Slideshow Builder (spec/57, decision M5e-6): "Add to Slideshow" for the checked files (right-click menu, Toolbar) and for
/// one row (Actions column); the Slideshow reads the analysis of its files here, so files added on its page are imported into this list too.
/// </summary>
public sealed partial class FilesPageViewModel
{
    public const string AddRowToSlideshowTip = "Add this file to the Slideshow Builder";
    public const string AddCheckedToSlideshowTip = "Add the checked files to the Slideshow Builder, in the order of the list";

    /// <summary>Set by the main window: adds paths to the Slideshow Builder and returns how many were added.</summary>
    public Func<IReadOnlyList<string>, int>? AddToSlideshow { get; set; }

    /// <summary>Set by the main window: shows the Slideshow Builder page.</summary>
    public Action? ShowSlideshow { get; set; }

    /// <summary>Set by the main window: opens a file in the Cutter and shows its page (spec/59).</summary>
    public Action<string>? SendToCutter { get; set; }

    /// <summary>Analysis results were applied or an import ended: what <see cref="MediaOf"/> answers may have changed.</summary>
    public event EventHandler? MediaChanged;

    /// <summary>The analysis of a listed file: its state and what was found; null when the file is not in the list.</summary>
    public (MediaProbeState State, MediaInfo? Info)? MediaOf(string path) =>
        string.IsNullOrWhiteSpace(path) || _list.FindFile(path) is not { } file ? null : (file.ProbeState, file.Media);

    /// <summary>Imports the files the list does not have yet (the Slideshow page's Add files... and drop).</summary>
    public void ImportMissing(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var missing = paths.Where(p => !string.IsNullOrWhiteSpace(p) && _list.FindFile(p) is null).Distinct(Core.Paths.PathKey.Comparer).ToList();
        if (missing.Count > 0)
        {
            Import(missing);
        }
    }

    private void RaiseMediaChanged() => MediaChanged?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void AddCheckedToSlideshow() => SendToSlideshow([.. CheckedShownFiles.Select(f => f.Path)]);

    [RelayCommand]
    private void AddRowToSlideshow(FileRowViewModel? row)
    {
        if (row?.Node is FileNode file)
        {
            SendToSlideshow([file.Path]);
        }
    }

    [RelayCommand]
    private void SendRowToCutter(FileRowViewModel? row)
    {
        if (row is { CanSendToCutter: true, Node: FileNode file })
        {
            SendToCutter?.Invoke(file.Path);
        }
    }

    private void SendToSlideshow(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || AddToSlideshow is not { } add)
        {
            return;
        }

        var added = add(paths);
        var text = added == 1 ? "1 file added to the Slideshow Builder" : $"{added} files added to the Slideshow Builder";
        Notice.Show(text, NoticeKind.Success, "Open Slideshow", ShowSlideshow);
    }
}
