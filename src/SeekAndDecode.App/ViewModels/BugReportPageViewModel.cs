using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Help;
using SeekAndDecode.Core.BugReports;
using SeekAndDecode.Infrastructure.BugReports;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Bug Report page (spec/20): a short guided form. The report is saved as a Markdown file with fixed headings, the environment and the end
/// of the log, in the bug-reports folder, so it can be read later to find the bug. Nothing is sent automatically: the page shows the
/// developer address with a Copy address button; the user sends the report with their own email program.
/// </summary>
public sealed partial class BugReportPageViewModel : PageViewModel
{
    public const int LogLines = 200;

    private readonly IBugReportStore _store;
    private readonly IShellLauncher _shell;
    private readonly IAppLog _log;
    private readonly Func<BugEnvironment> _environment;

    public BugReportPageViewModel(IBugReportStore store, IShellLauncher shell, IAppLog log, Func<BugEnvironment> environment)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        SelectedArea = AreaChoices[^1];
        SelectedFrequency = FrequencyChoices[0];
    }

    public override string Title => "Bug Report";

    public static IReadOnlyList<Choice<BugArea>> AreaChoices { get; } =
        [.. Enum.GetValues<BugArea>().Select(a => new Choice<BugArea>(a, BugReportFormatter.AreaLabel(a)))];

    public static IReadOnlyList<Choice<BugFrequency>> FrequencyChoices { get; } =
        [.. Enum.GetValues<BugFrequency>().Select(f => new Choice<BugFrequency>(f, BugReportFormatter.FrequencyLabel(f)))];

    /// <summary>"How to write a good report": short tips shown next to the form.</summary>
    public static IReadOnlyList<string> Tips { get; } =
    [
        "One problem per report.",
        "Title: what goes wrong, in a few words (\"Rename skips files on the NAS\").",
        "Steps: numbered, from opening the app, with the real folders and buttons (\"1. Import path \\\\nas\\media  2. Check 3 files  3. Rename\").",
        "Expected and what happened: say both, even if it seems obvious.",
        "Error message: copy the exact text if a message appeared.",
        "Try it again once: does it happen every time?",
    ];

    [ObservableProperty]
    public partial string ReportTitle { get; set; } = "";

    [ObservableProperty]
    public partial Choice<BugArea> SelectedArea { get; set; }

    [ObservableProperty]
    public partial Choice<BugFrequency> SelectedFrequency { get; set; }

    [ObservableProperty]
    public partial string Steps { get; set; } = "";

    [ObservableProperty]
    public partial string Expected { get; set; } = "";

    [ObservableProperty]
    public partial string Actual { get; set; } = "";

    [ObservableProperty]
    public partial string ErrorText { get; set; } = "";

    [ObservableProperty]
    public partial string Extra { get; set; } = "";

    /// <summary>Adds the last lines of the app log (they may contain file and folder names).</summary>
    [ObservableProperty]
    public partial bool IncludeLog { get; set; } = true;

    /// <summary>What is still missing before saving (one line each).</summary>
    [ObservableProperty]
    public partial string ValidationText { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    /// <summary>"Report saved: ..." after saving.</summary>
    [ObservableProperty]
    public partial string SavedText { get; private set; } = "";

    [ObservableProperty]
    public partial string SavedPath { get; private set; } = "";

    public BugReport CurrentReport => new()
    {
        Title = ReportTitle,
        Area = SelectedArea.Value,
        Frequency = SelectedFrequency.Value,
        Steps = Steps,
        Expected = Expected,
        Actual = Actual,
        ErrorText = ErrorText,
        Extra = Extra,
    };

    /// <summary>The full report text, as saved (also for Copy).</summary>
    public string BuildReport(BugEnvironment environment, IReadOnlyList<string>? logLines) =>
        BugReportFormatter.ToMarkdown(CurrentReport, environment, logLines);

    /// <summary>Checks the form; true when it can be saved or copied.</summary>
    public bool CheckForm()
    {
        var missing = BugReportFormatter.Validate(CurrentReport);
        ValidationText = string.Join(Environment.NewLine, missing);
        return missing.Count == 0;
    }

    /// <summary>The report text for Copy, built off the UI thread (it reads the log); null when the form is not complete.</summary>
    public async Task<string?> BuildForCopyAsync()
    {
        if (!CheckForm())
        {
            return null;
        }

        var environment = _environment();
        var include = IncludeLog;
        var lines = await Task.Run(() => include ? ReadLog() : null);
        return BuildReport(environment, lines);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        SavedText = "";
        if (!CheckForm())
        {
            return;
        }

        IsSaving = true;
        try
        {
            var environment = _environment();
            var report = CurrentReport;
            var include = IncludeLog;
            var path = await Task.Run(() =>
            {
                var text = BugReportFormatter.ToMarkdown(report, environment, include ? ReadLog() : null);
                return _store.Save(BugReportFormatter.FileName(report, environment.Time), text);
            });
            SavedPath = path;
            SavedText = $"Report saved: {path}";
            _log.Info($"Bug report saved: {path}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error("Could not save the bug report", ex);
            SavedText = $"Could not save the report: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>Called by the view after the report text was put on the clipboard.</summary>
    public void NoteCopied() => SavedText = "Report copied to the clipboard. It is not saved: use Save report to keep a file.";

    /// <summary>Where to send the report (shown on the page, never used by the app itself).</summary>
    public static string DeveloperEmail => AppCredits.Email;

    public static string SendText =>
        $"Save the report, then send the file (or paste the copied text) by email to {AppCredits.Author} at this address. "
        + "Nothing is sent automatically.";

    /// <summary>Shown in the Send the report box after Copy address.</summary>
    public TimedNotice AddressNoticeLine { get; } = new();

    public string AddressNotice => AddressNoticeLine.Text;

    /// <summary>Called by the view after the address was put on the clipboard.</summary>
    public void NoteAddressCopied() => AddressNoticeLine.Show("Address copied to the clipboard.", NoticeKind.Success);

    public void NoteAddressCopyFailed(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        _log.Warn("Could not copy the address", ex);
        AddressNoticeLine.Show($"Could not copy the address: {ex.Message}", NoticeKind.Error);
    }

    public void NoteCopyFailed(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        _log.Warn("Could not copy the bug report", ex);
        SavedText = $"Could not copy the report: {ex.Message}";
    }

    [RelayCommand]
    private void OpenReportsFolder()
    {
        try
        {
            _store.EnsureFolder();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("Could not create the bug reports folder", ex);
        }

        _shell.OpenFolder(_store.Folder);
    }

    /// <summary>Empties the form for a new report.</summary>
    [RelayCommand]
    private void NewReport()
    {
        ReportTitle = Steps = Expected = Actual = ErrorText = Extra = "";
        SelectedArea = AreaChoices[^1];
        SelectedFrequency = FrequencyChoices[0];
        IncludeLog = true;
        ValidationText = SavedText = SavedPath = "";
    }

    private IReadOnlyList<string> ReadLog()
    {
        try
        {
            return _store.ReadLogTail(LogLines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [$"(the log could not be read: {ex.Message})"];
        }
    }
}
