namespace SeekAndDecode.Core.Renaming;

/// <summary>One file move of a <see cref="RenameSequence"/>: <paramref name="File"/> is the index of the file in the batch.</summary>
public sealed record RenameStep(int File, string OldPath, string NewPath, bool ToTemporary);

/// <summary>What a step did, as reported by the renamer.</summary>
public sealed record RenameStepResult(RenameStep Step, bool Renamed, string? Error);

/// <summary>
/// The end result for one file of the batch; <c>CurrentPath</c> is where the file is now: the new path, the old path, or a temporary
/// name when it could not be moved back.
/// </summary>
public sealed record RenameFileResult(string OldPath, string NewPath, bool Renamed, string? Error, string CurrentPath);

/// <summary>
/// The "safe order" for a batch rename (spec/35, user 2026-11-04): a file whose new name is still the current name of another file of the
/// batch waits until that file has moved; files that swap names (a cycle) go through a temporary name in the same folder. Nothing is ever
/// overwritten: the renamer still refuses a name that exists. Pure: the steps are run by the renamer.
/// </summary>
public static class RenameSequence
{
    /// <summary>Prefix of the temporary names, unlikely to exist: "~sad-rename-1~a.mp4".</summary>
    public const string TemporaryPrefix = "~sad-rename-";

    public static IReadOnlyList<RenameStep> Build(IReadOnlyList<(string OldPath, string NewPath)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var current = items.Select(i => i.OldPath).ToList();
        var pending = Enumerable.Range(0, items.Count).ToList();
        var steps = new List<RenameStep>(items.Count);
        var temporary = 0;
        while (pending.Count > 0)
        {
            // A file can move when no other pending file still sits on its new name (a case-only rename only blocks itself)
            var next = pending.FirstOrDefault(i => !pending.Any(j => j != i && Same(current[j], items[i].NewPath)), -1);
            if (next >= 0)
            {
                steps.Add(new RenameStep(next, current[next], items[next].NewPath, ToTemporary: false));
                current[next] = items[next].NewPath;
                pending.Remove(next);
                continue;
            }

            // Every pending file waits for another: a cycle. The first one steps aside to a temporary name and frees its name.
            var first = pending[0];
            temporary++;
            var temp = Path.Combine(Path.GetDirectoryName(current[first]) ?? "", $"{TemporaryPrefix}{temporary}~{Path.GetFileName(items[first].OldPath)}");
            steps.Add(new RenameStep(first, current[first], temp, ToTemporary: true));
            current[first] = temp;
        }

        return steps;
    }

    /// <summary>
    /// Per file: renamed when its last step worked. A file left on a temporary name (its final step failed) is listed by
    /// <see cref="Stranded"/> so it can be moved back to its old name.
    /// </summary>
    public static IReadOnlyList<RenameFileResult> Summarize(IReadOnlyList<(string OldPath, string NewPath)> items, IReadOnlyList<RenameStepResult> results)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(results);
        var summary = new List<RenameFileResult>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var (oldPath, newPath) = items[i];
            var mine = results.Where(r => r.Step.File == i).ToList();
            var position = oldPath;
            string? error = null;
            foreach (var r in mine)
            {
                if (r.Renamed)
                {
                    position = r.Step.NewPath;
                }
                else
                {
                    error ??= r.Error;
                }
            }

            var renamed = Same(position, newPath) && mine.Count > 0 && mine[^1].Renamed;
            summary.Add(new RenameFileResult(oldPath, newPath, renamed, renamed ? null : error ?? "Cancelled", position));
        }

        return summary;
    }

    /// <summary>Files left on a temporary name: move them back to their old name (or keep the temporary name if that fails).</summary>
    public static IReadOnlyList<(string OldPath, string NewPath)> Stranded(IReadOnlyList<RenameFileResult> summary) =>
        [.. summary.Where(s => !s.Renamed && !Same(s.CurrentPath, s.OldPath)).Select(s => (s.CurrentPath, s.OldPath))];

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
