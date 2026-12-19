using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Conversion;

/// <summary>A file loaded in the Render Queue panel: its analysis may still be missing.</summary>
public sealed record PanelFile(string Path, MediaKind Kind, MediaInfo? Info, bool AnalysisFailed = false);

/// <summary>
/// One output the panel would queue. <see cref="Problem"/> set: it cannot be queued (shown in red). <see cref="Exists"/>: the name is taken
/// (a file on disk or an output of the queue) and the user decides what happens (spec/60 conflicts).
/// </summary>
public sealed record PlannedOutput(PanelFile File, ConversionFunction? Function, OutputPart Part, string? TargetPath, string? Problem, bool Exists, string? Note = null)
{
    public bool CanQueue => Problem is null && TargetPath is not null && Function is not null;
}

/// <summary>Turns the files of the panel and its choices into outputs and then jobs (spec/60). Pure: existence comes from the caller.</summary>
public static class ConversionPlanner
{
    public const string NotAnalysed = "Not analysed yet: wait for the analysis to finish.";
    public const string Unreadable = "This file could not be analysed, so it cannot be converted.";
    public const string SameNameInBatch = "Another file of this conversion has the same output name: this one gets a number.";

    public static IReadOnlyList<PlannedOutput> Plan(IReadOnlyList<PanelFile> files, ConversionSettings settings, Func<string, bool> exists, Func<string, bool> reserved)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(exists);
        ArgumentNullException.ThrowIfNull(reserved);
        var options = settings.Options.Normalized();
        var planned = new List<PlannedOutput>();
        var taken = new HashSet<string>(PathKey.Comparer);
        foreach (var file in files)
        {
            if (file.Info is not { } info)
            {
                planned.Add(new PlannedOutput(file, null, OutputPart.Whole, null, file.AnalysisFailed ? Unreadable : NotAnalysed, false));
                continue;
            }

            var function = ConversionCatalog.Find(settings.FunctionFor(info.Kind));
            var refusal = function is null ? "No target chosen for this type of file." : function.Refusal(info);
            if (function is null || refusal is not null)
            {
                planned.Add(new PlannedOutput(file, function, OutputPart.Whole, null, refusal, false));
                continue;
            }

            var source = new ConversionSource(file.Path, info);
            foreach (var part in function.Outputs(source, options))
            {
                var target = OutputNaming.Target(file.Path, function, part, settings.Output);
                if (!target.IsValid)
                {
                    planned.Add(new PlannedOutput(file, function, part, null, target.Problem, false));
                    continue;
                }

                var path = target.Path!;
                string? note = null;
                if (taken.Contains(PathKey.Normalize(path)))
                {
                    path = OutputNaming.NumberedPath(path, p => taken.Contains(PathKey.Normalize(p)) || exists(p) || reserved(p));
                    note = SameNameInBatch;
                }

                taken.Add(PathKey.Normalize(path));
                planned.Add(new PlannedOutput(file, function, part, path, null, note is null && (exists(path) || reserved(path)), note));
            }
        }

        return planned;
    }

    /// <summary>The job of a planned output once its conflict, if any, is decided.</summary>
    public static ConversionJob Job(PlannedOutput output, ConversionSettings settings, string finalPath, bool mayReplace)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(settings);
        if (!output.CanQueue)
        {
            throw new ArgumentException("This output cannot be queued: " + output.Problem, nameof(output));
        }

        return new ConversionJob(
            new EquatableArray<ConversionSource>([new ConversionSource(output.File.Path, output.File.Info!)]),
            output.Function!.Id,
            settings.Options.Normalized(),
            settings.Output,
            finalPath,
            output.Part.AudioTrack,
            mayReplace);
    }

    /// <summary>"3 files: 2 video, 1 image".</summary>
    public static string FilesSummary(IReadOnlyList<PanelFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count == 0)
        {
            return "No files";
        }

        var parts = new List<string>();
        foreach (var (kind, name) in new[] { (MediaKind.Video, "video"), (MediaKind.Image, "image"), (MediaKind.Audio, "audio") })
        {
            var count = files.Count(f => (f.Info?.Kind ?? f.Kind) == kind);
            if (count > 0)
            {
                parts.Add($"{count} {name}");
            }
        }

        return $"{files.Count} file{(files.Count == 1 ? "" : "s")}: {string.Join(", ", parts)}";
    }
}
