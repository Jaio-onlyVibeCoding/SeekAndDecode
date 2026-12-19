using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>What happened to one file of a rename batch.</summary>
public sealed record RenameOutcome(string OldPath, string NewPath, bool Renamed, string? Error);

/// <summary>
/// Renames source files (spec/35): the only change this app makes to the user's media. Same folder only, never overwrites, never touches
/// the content. Every rename and every failure is written to the log.
/// </summary>
public interface IFileRenamer
{
    /// <summary>Renames each pair in order; a failure skips that file and goes on. Stops before the next file when cancelled.</summary>
    IReadOnlyList<RenameOutcome> Rename(IReadOnlyList<(string OldPath, string NewPath)> items, IProgress<int>? progress, CancellationToken cancellationToken);
}

public sealed class FileRenamer(IAppLog log) : IFileRenamer
{
    private readonly IAppLog _log = log ?? throw new ArgumentNullException(nameof(log));

    public IReadOnlyList<RenameOutcome> Rename(IReadOnlyList<(string OldPath, string NewPath)> items, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var outcomes = new List<RenameOutcome>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var (oldPath, newPath) = items[i];
            var outcome = RenameOne(oldPath, newPath);
            outcomes.Add(outcome);
            if (outcome.Renamed)
            {
                _log.Info($"Renamed: {oldPath} -> {newPath}");
            }
            else
            {
                _log.Warn($"Not renamed: {oldPath} -> {newPath}: {outcome.Error}");
            }

            progress?.Report(i + 1);
        }

        return outcomes;
    }

    private static RenameOutcome RenameOne(string oldPath, string newPath)
    {
        try
        {
            if (!string.Equals(Path.GetDirectoryName(oldPath), Path.GetDirectoryName(newPath), StringComparison.OrdinalIgnoreCase))
            {
                return new RenameOutcome(oldPath, newPath, false, "Only renaming inside the same folder is allowed");
            }

            if (!File.Exists(oldPath))
            {
                return new RenameOutcome(oldPath, newPath, false, "The file is no longer there");
            }

            var caseOnly = string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && (File.Exists(newPath) || Directory.Exists(newPath)))
            {
                return new RenameOutcome(oldPath, newPath, false, $"\"{Path.GetFileName(newPath)}\" already exists (never overwritten)");
            }

            File.Move(oldPath, newPath, overwrite: false);
            return new RenameOutcome(oldPath, newPath, true, null);
        }
        catch (IOException ex) when (FileLockInfo.IsInUse(ex))
        {
            // Another program has the file open: say which one when Windows knows (spec/35)
            return new RenameOutcome(oldPath, newPath, false, SeekAndDecode.Core.Renaming.RenameMessages.InUse(FileLockInfo.WhoIsUsing(oldPath)));
        }
        catch (IOException ex)
        {
            return new RenameOutcome(oldPath, newPath, false, ex.Message.Trim());
        }
        catch (UnauthorizedAccessException)
        {
            return new RenameOutcome(oldPath, newPath, false, "Access denied (read-only file, folder or share)");
        }
        catch (ArgumentException ex)
        {
            return new RenameOutcome(oldPath, newPath, false, ex.Message.Trim());
        }
        catch (NotSupportedException ex)
        {
            return new RenameOutcome(oldPath, newPath, false, ex.Message.Trim());
        }
    }
}
