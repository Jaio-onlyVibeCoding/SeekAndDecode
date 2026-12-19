using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Conversion;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>Convert from the list (spec/30, spec/60): the row icon, the right click item and the toolbar load files into the Render Queue panel.</summary>
#pragma warning disable CA1001 // See the main file: this view model lives as long as the app
public sealed partial class FilesPageViewModel
#pragma warning restore CA1001
{
    public const string ConvertRowTip = "Convert: load this file into the Render Queue panel";
    public const string ConvertCheckedTip = "Load the checked files into the Render Queue panel";
    public const string NoQueueTip = "Conversion is not available";

    private IReadOnlySet<string> _sourcesInQueue = new HashSet<string>(PathKey.Comparer);

    /// <summary>The Render Queue panel; null only when the app runs without the conversion services.</summary>
    public RenderQueueViewModel? RenderQueue { get; private set; }

    /// <summary>
    /// The original files listed in this page (not converted rows). Read on the UI thread by every writer of new files (Render Queue, Display Builder):
    /// none of them ever replaces one of these, as they are the user's source media.
    /// </summary>
    /// <summary>The file is read or written by a job of the Render Queue: nothing else may replace it (decision R2-3).</summary>
    public bool IsUsedByRenderQueue(string path) => RenderQueue?.IsInUse(path) == true;

    /// <summary>Another feature (a Display Builder save) replaced this file: if it is listed, its size and analysis are read again.</summary>
    public void FileReplaced(string path)
    {
        try
        {
            if (_list.FindFile(path) is { } file)
            {
                AnalyseAgain([file]);
            }
        }
        catch (Exception ex)
        {
            _log.Error("The replaced file could not be analysed again", ex);
        }
    }

    public bool CanConvert => RenderQueue is not null;

    /// <summary>The overall progress bar in the Render Queue bar (spec/60).</summary>
    public double ConversionPercent => RenderQueue?.OverallPercent ?? 0;

    public bool ShowConversionProgress => RenderQueue?.OverallPercent is not null;

    public string ConvertRowToolTip => CanConvert ? ConvertRowTip : NoQueueTip;

    public string ConvertCheckedToolTip => CanConvert ? ConvertCheckedTip : NoQueueTip;

    /// <summary>Convert in the toolbar: the conversion services are there and some files are checked.</summary>
    public bool CanConvertChecked => CanConvert && HasCheckedFiles;

    partial void OnHasCheckedFilesChanged(bool value) => OnPropertyChanged(nameof(CanConvertChecked));

    private void InitRenderQueue()
    {
        if (_services.Queue is not { } queue)
        {
            return;
        }

        RenderQueue = new RenderQueueViewModel(
            queue,
            _settings,
            _log,
            start => _services.Picker.PickExportFolderAsync(start, null),
            _services.FileExists ?? File.Exists);
        RenderQueue.RevealRequested += RevealConverted;
        RenderQueue.ShowInFolderRequested += ShowJobOutputInFolder;
        RenderQueue.PropertyChanged += OnRenderQueuePropertyChanged;
        RenderQueue.SourcesInQueueChanged += OnSourcesInQueueChanged;
        RenderQueue.JobEnded += OnConversionEnded;
        RenderQueue.JobEnded += (_, result) => PlayCompletionSound(CompletionSounds.ForJobEnd(result.Status, _settings.Current.Notifications));
        RenderQueue.QueueEnded += outcome => PlayCompletionSound(CompletionSounds.ForQueueEnd(outcome, _settings.Current.Notifications));
    }

    /// <summary>The button of a done job whose file is not listed (a Timecoder WAV, decision M5d-6): Explorer with the file selected.</summary>
    private async void ShowJobOutputInFolder(string path)
    {
        try
        {
            var shell = _services.Shell;
            if (await Task.Run(() => shell.ShowFileInExplorer(path)) == Infrastructure.Shell.LaunchResult.NotFound)
            {
                Notice.Show($"{Path.GetFileName(path)} is no longer in its folder.", NoticeKind.Warning);
            }
        }
        catch (Exception ex)
        {
            _log.Error("The finished job's file could not be shown in Explorer", ex);
        }
    }

    /// <summary>
    /// The select button of a done job (decision M5-10): selects the converted file in the list, opening its folders and its source's converted
    /// files; a file removed from the list or hidden by a filter gives a notice.
    /// </summary>
    private void RevealConverted(string path)
    {
        try
        {
            if (_list.FindFile(path)?.Source is { IsConvertedExpanded: false } source)
            {
                MediaList.SetConvertedExpanded(source, true);
            }

            if (RevealInList(path) is { } message)
            {
                Notice.Show(message, NoticeKind.Warning);
            }
        }
        catch (Exception ex)
        {
            _log.Error("The converted file could not be shown in the list", ex);
        }
    }

    /// <summary>Completion sounds (spec/60): played off the UI thread, never in the way.</summary>
    private void PlayCompletionSound(SoundRequest? request)
    {
        if (request is { } sound && _services.Sounds is { } player)
        {
            _ = Task.Run(() => player.Play(sound));
        }
    }

    /// <summary>
    /// A conversion ended well (spec/30 "Converted files shown under their source"): the output becomes a row under its source and is
    /// analysed. Failed, cancelled or skipped conversions add nothing; a source removed from the list meanwhile gets no row.
    /// </summary>
    private async void OnConversionEnded(QueueEntry entry, JobRunResult result)
    {
        try
        {
            // A slideshow has many sources: its output joins the list as a normal file, with no parent (spec/57)
            if (result.Status == JobStatus.Done && result.OutputPath is { } shown && entry.Job is SlideshowJob)
            {
                Import([shown]);
                return;
            }

            // A Cutter export is a converted row under the file cut, tagged "Cut" (spec/59)
            if (result.Status == JobStatus.Done && result.OutputPath is { } cutOutput && entry.Job is CutJob cut)
            {
                var kind = CutFormats.IsAudioOutput(cut.Source, cut.Export) ? MediaKind.Audio : MediaKind.Video;
                await AddConvertedRowAsync(cut.Source.Path, cutOutput, kind, CutJob.RowTag);
                return;
            }

            if (result.Status != JobStatus.Done || result.OutputPath is not { } output || entry.Job is not ConversionJob job || job.Sources.Count == 0)
            {
                return;
            }

            var tag = ConversionCatalog.Tag(job.FunctionId, job.Options, job.Sources[0]);
            await AddConvertedRowAsync(job.Sources[0].Path, output, ConversionCatalog.OutputKind(job.FunctionId), tag);
        }
        catch (Exception ex)
        {
            _log.Error("The converted file could not be added to the list", ex);
        }
    }

    /// <summary>The output becomes a row under its source and is analysed; a source removed from the list meanwhile gets no row.</summary>
    private async Task AddConvertedRowAsync(string sourcePath, string output, MediaKind kind, string tag)
    {
        // Size and dates in one request, off the UI thread (the lister never throws: a failure leaves 0 and no dates)
        var lister = _services.Lister;
        var (found, _) = await Task.Run(() => lister.GetEntry(output));
        if (_list.FindFile(sourcePath) is not { } source)
        {
            return;
        }

        if (_list.AddConverted(source, output, found?.Size ?? 0, kind, tag) is { } row)
        {
            MediaList.SetDates(row, found?.LastWriteUtc ?? default, found?.CreatedUtc ?? default);
            StartAnalysisOfNewFiles();
            RefreshRows();
            RefreshStates();
        }
    }

    [RelayCommand]
    private void ConvertRow(FileRowViewModel? row)
    {
        if (row?.Node is FileNode file)
        {
            LoadIntoRenderQueue([file]);
        }
    }

    [RelayCommand]
    private void ConvertChecked() => LoadIntoRenderQueue([.. CheckedShownFiles]);

    /// <summary>Pressing Convert opens the panel with the files loaded (spec/20).</summary>
    private void LoadIntoRenderQueue(IReadOnlyList<FileNode> files)
    {
        if (RenderQueue is not { } queue || files.Count == 0)
        {
            return;
        }

        queue.Load([.. files.Select(ToPanelFile)], path => _list.FindFile(path) is { } found ? ToPanelFile(found) : null);
        IsConversionPanelExpanded = true;
    }

    private static PanelFile ToPanelFile(FileNode file) =>
        new(file.Path, file.EffectiveKind, file.Media, file.Media is null && file.ProbeState is MediaProbeState.Failed or MediaProbeState.TimedOut);

    private void OnRenderQueuePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RenderQueueViewModel.Summary) or nameof(RenderQueueViewModel.HasJobs))
        {
            OnPropertyChanged(nameof(ConversionSummary));
        }
        else if (e.PropertyName == nameof(RenderQueueViewModel.OverallPercent))
        {
            OnPropertyChanged(nameof(ConversionPercent));
            OnPropertyChanged(nameof(ShowConversionProgress));
        }
    }

    private void OnSourcesInQueueChanged(IReadOnlySet<string> sources)
    {
        _sourcesInQueue = sources;
        foreach (var (file, row) in _fileRows)
        {
            row.IsInRenderQueue = sources.Contains(file.Path);
        }
    }
}
