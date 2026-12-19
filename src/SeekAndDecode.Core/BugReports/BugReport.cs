using System.Globalization;
using System.Text;

namespace SeekAndDecode.Core.BugReports;

/// <summary>The part of the app where the problem shows up (the "Where" choice of the form).</summary>
public enum BugArea
{
    ImportingFiles,
    FileList,
    CheckingFiles,
    SearchAndFilter,
    NameAlerts,
    Renaming,
    NetworkShares,
    Settings,
    MapBuilder,
    StartupOrCrash,
    Other,
}

public enum BugFrequency
{
    Always,
    Sometimes,
    Once,
}

/// <summary>What the user typed in the Bug Report form (spec/20 "Bug Report").</summary>
public sealed record BugReport
{
    public string Title { get; init; } = "";

    public BugArea Area { get; init; } = BugArea.Other;

    public BugFrequency Frequency { get; init; } = BugFrequency.Always;

    public string Steps { get; init; } = "";

    public string Expected { get; init; } = "";

    public string Actual { get; init; } = "";

    /// <summary>The exact error text, if a message appeared (optional).</summary>
    public string ErrorText { get; init; } = "";

    public string Extra { get; init; } = "";
}

/// <summary>Technical details added to every report, so the bug can be found without asking (no passwords, no file contents).</summary>
public sealed record BugEnvironment(
    string AppVersion,
    string OperatingSystem,
    string Tools,
    string CurrentPage,
    int ListedFiles,
    int CheckedFiles,
    string SettingsSummary,
    DateTimeOffset Time);

/// <summary>Checks the form and writes the report as Markdown with fixed headings (easy to read for a person and for a tool).</summary>
public static class BugReportFormatter
{
    public const string Marker = "<!-- Seek and Decode bug report, format 1 -->";

    public static string AreaLabel(BugArea area) => area switch
    {
        BugArea.ImportingFiles => "Importing files",
        BugArea.FileList => "File list",
        BugArea.CheckingFiles => "Checking files",
        BugArea.SearchAndFilter => "Search and filter",
        BugArea.NameAlerts => "Name alerts",
        BugArea.Renaming => "Renaming",
        BugArea.NetworkShares => "Network shares",
        BugArea.Settings => "Settings",
        BugArea.MapBuilder => "Pixelmap Builder",
        BugArea.StartupOrCrash => "Start-up or crash",
        _ => "Other",
    };

    public static string FrequencyLabel(BugFrequency frequency) => frequency switch
    {
        BugFrequency.Always => "Every time",
        BugFrequency.Sometimes => "Sometimes",
        _ => "Only once so far",
    };

    /// <summary>What is still missing; empty when the report can be saved.</summary>
    public static IReadOnlyList<string> Validate(BugReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var missing = new List<string>();
        if ((report.Title ?? "").Trim().Length < 5)
        {
            missing.Add("Write a short title (at least 5 characters).");
        }

        if ((report.Steps ?? "").Trim().Length == 0)
        {
            missing.Add("Write the steps that lead to the problem.");
        }

        if ((report.Actual ?? "").Trim().Length == 0)
        {
            missing.Add("Write what happened.");
        }

        return missing;
    }

    /// <summary>"bug-20261103-213012-rename-skips-files.md".</summary>
    public static string FileName(BugReport report, DateTimeOffset time)
    {
        ArgumentNullException.ThrowIfNull(report);
        var slug = new string([.. (report.Title ?? "").ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '-')]);
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        slug = slug.Trim('-');
        if (slug.Length > 40)
        {
            slug = slug[..40].TrimEnd('-');
        }

        return $"bug-{time.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}{(slug.Length > 0 ? "-" + slug : "")}.md";
    }

    public static string ToMarkdown(BugReport report, BugEnvironment environment, IReadOnlyList<string>? logLines)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(environment);
        var md = new StringBuilder();
        md.AppendLine(Marker);
        md.AppendLine(CultureInfo.InvariantCulture, $"# {OneLine(report.Title)}");
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"- Where: {AreaLabel(report.Area)}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- How often: {FrequencyLabel(report.Frequency)}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Reported: {environment.Time.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
        Section(md, "Steps to reproduce", report.Steps);
        Section(md, "Expected", report.Expected);
        Section(md, "What happened", report.Actual);
        if (!string.IsNullOrWhiteSpace(report.ErrorText))
        {
            md.AppendLine();
            md.AppendLine("## Error message");
            md.AppendLine("```");
            md.AppendLine(report.ErrorText.Trim());
            md.AppendLine("```");
        }

        Section(md, "Other notes", report.Extra);
        md.AppendLine();
        md.AppendLine("## Environment");
        md.AppendLine(CultureInfo.InvariantCulture, $"- App version: {environment.AppVersion}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Windows: {environment.OperatingSystem}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- ffmpeg: {environment.Tools}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Page when reporting: {environment.CurrentPage}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Files in the list: {environment.ListedFiles} ({environment.CheckedFiles} checked)");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Settings: {environment.SettingsSummary}");
        md.AppendLine();
        md.AppendLine("## Log (last lines)");
        if (logLines is null)
        {
            md.AppendLine("Not included (the user chose not to add it).");
        }
        else
        {
            md.AppendLine("```");
            foreach (var line in logLines)
            {
                md.AppendLine(line);
            }

            md.AppendLine("```");
        }

        return md.ToString();
    }

    private static void Section(StringBuilder md, string heading, string? text)
    {
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"## {heading}");
        md.AppendLine(string.IsNullOrWhiteSpace(text) ? "(not given)" : text.Trim());
    }

    private static string OneLine(string? text) => string.Join(' ', (text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
}
