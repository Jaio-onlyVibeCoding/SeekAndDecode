using System.Globalization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Transfers;

/// <summary>Copy files or Move files (spec/35 "Copy and Move", decision R2-1 (2), R2-8).</summary>
public enum TransferMode
{
    Copy,
    Move,
}

/// <summary>What to do when a file with the same name is already in the target folder.</summary>
public enum NameTakenChoice
{
    /// <summary>The file is left out (the default).</summary>
    Skip,

    /// <summary>The file gets the first free numbered name: clip_2.mov (decision R3-1).</summary>
    Number,

    /// <summary>The file there is replaced and deleted for good; only while "Allow overwriting files" is on (decision R2-3).</summary>
    Replace,
}

public enum TransferStatus
{
    /// <summary>Goes to the target folder under its own name.</summary>
    Ready,

    /// <summary>Goes to the target folder under a numbered name.</summary>
    Numbered,

    /// <summary>Replaces the file with the same name there.</summary>
    Replaces,

    SameFolder,
    NameTaken,
    Duplicate,
    TooLong,
    UsedByConversion,
}

/// <summary>One file of the preview.</summary>
public sealed record TransferRow(string SourcePath, string TargetPath, TransferStatus Status, string Text)
{
    public bool WillRun => Status is TransferStatus.Ready or TransferStatus.Numbered or TransferStatus.Replaces;

    public string Name => PathText.FileName(SourcePath);

    public string TargetName => PathText.FileName(TargetPath);
}

/// <summary>The preview of a Copy or Move: one row per file, in the order given.</summary>
public sealed record TransferPlan(TransferMode Mode, string TargetFolder, IReadOnlyList<TransferRow> Rows)
{
    public int RunCount => Rows.Count(r => r.WillRun);

    public int LeftOutCount => Rows.Count - RunCount;

    /// <summary>"3 to copy - 1 left out".</summary>
    public string Summary
    {
        get
        {
            var verb = Mode == TransferMode.Copy ? "copy" : "move";
            var text = RunCount == 1 ? $"1 file to {verb}" : $"{RunCount} files to {verb}";
            return LeftOutCount == 0 ? text : $"{text} - {LeftOutCount} left out";
        }
    }
}

/// <summary>
/// Plans a Copy or Move of files to one folder (spec/35 "Copy and Move"). Pure: whether a name exists on disk and whether a file is used
/// by the Render Queue are asked through the functions given (the App asks them off the UI thread).
/// </summary>
public static class TransferPlanner
{
    /// <summary>Longest full path Windows accepts without the long path prefix (like Rename, spec/35).</summary>
    public const int MaxPathLength = 259;

    public static TransferPlan Plan(
        IReadOnlyList<string> sources,
        string targetFolder,
        TransferMode mode,
        NameTakenChoice choice,
        bool allowOverwriting,
        Func<string, bool> existsOnDisk,
        Func<string, bool> usedByConversion)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(targetFolder);
        ArgumentNullException.ThrowIfNull(existsOnDisk);
        ArgumentNullException.ThrowIfNull(usedByConversion);
        if (choice == NameTakenChoice.Replace && !allowOverwriting)
        {
            choice = NameTakenChoice.Skip;
        }

        var folder = targetFolder.TrimEnd('\\');
        var folderKey = PathKey.Normalize(folder);
        var sourceKeys = new HashSet<string>(sources.Select(PathKey.Normalize), PathKey.Comparer);
        var taken = new HashSet<string>(PathKey.Comparer); // target names given to earlier files of the batch
        var rows = new List<TransferRow>(sources.Count);
        foreach (var source in sources)
        {
            var name = PathText.FileName(source);
            var target = folder + "\\" + name;
            var targetKey = PathKey.Normalize(target);
            if (PathKey.Comparer.Equals(PathText.Folder(PathKey.Normalize(source)), folderKey))
            {
                rows.Add(new TransferRow(source, target, TransferStatus.SameFolder, "Already in this folder"));
                continue;
            }

            if (mode == TransferMode.Move && usedByConversion(source))
            {
                rows.Add(new TransferRow(source, target, TransferStatus.UsedByConversion, "Used by a conversion in the Render Queue: not moved"));
                continue;
            }

            var status = TransferStatus.Ready;
            var text = mode == TransferMode.Copy ? "Will be copied" : "Will be moved";
            var inBatch = taken.Contains(targetKey);
            var onDisk = !inBatch && existsOnDisk(target);
            if (inBatch || onDisk)
            {
                switch (choice)
                {
                    case NameTakenChoice.Number:
                        target = FreeNumberedName(folder, name, taken, existsOnDisk);
                        targetKey = PathKey.Normalize(target);
                        status = TransferStatus.Numbered;
                        text = $"As {PathText.FileName(target)}";
                        break;
                    case NameTakenChoice.Replace when onDisk && sourceKeys.Contains(targetKey):
                        rows.Add(new TransferRow(source, target, TransferStatus.NameTaken, "Name taken by another file of this batch: left out"));
                        continue;
                    case NameTakenChoice.Replace when onDisk && usedByConversion(target):
                        rows.Add(new TransferRow(source, target, TransferStatus.NameTaken, "Name taken by a file the Render Queue uses: never replaced"));
                        continue;
                    case NameTakenChoice.Replace when onDisk:
                        status = TransferStatus.Replaces;
                        text = "Replaces the file there (deleted for good)";
                        break;
                    default:
                        rows.Add(inBatch
                            ? new TransferRow(source, target, TransferStatus.Duplicate, "Another file of this batch has the same name: left out")
                            : new TransferRow(source, target, TransferStatus.NameTaken, "Name taken in that folder: left out"));
                        continue;
                }
            }

            if (target.Length > MaxPathLength)
            {
                rows.Add(new TransferRow(source, target, TransferStatus.TooLong, $"The new path is longer than {MaxPathLength} characters"));
                continue;
            }

            taken.Add(targetKey);
            rows.Add(new TransferRow(source, target, status, text));
        }

        return new TransferPlan(mode, folder, rows);
    }

    private static string FreeNumberedName(string folder, string name, HashSet<string> taken, Func<string, bool> existsOnDisk)
    {
        var dot = name.LastIndexOf('.');
        var stem = dot > 0 ? name[..dot] : name;
        var extension = dot > 0 ? name[dot..] : "";
        for (var number = 2; ; number++)
        {
            var candidate = folder + "\\" + OutputNaming.NumberedName(stem, number, extension);
            if (!taken.Contains(PathKey.Normalize(candidate)) && !existsOnDisk(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>The result line: "3 files copied, 1 not copied." / "(cancelled)".</summary>
    public static string ResultLine(TransferMode mode, int done, int failed, bool cancelled)
    {
        var verb = mode == TransferMode.Copy ? "copied" : "moved";
        var text = string.Create(CultureInfo.InvariantCulture, $"{done} {(done == 1 ? "file" : "files")} {verb}");
        if (failed > 0)
        {
            text += string.Create(CultureInfo.InvariantCulture, $", {failed} not {verb}");
        }

        return text + (cancelled ? " (cancelled)." : ".");
    }
}
