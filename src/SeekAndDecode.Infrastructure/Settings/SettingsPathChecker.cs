using SeekAndDecode.Core.Settings.Transfer;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Infrastructure.Settings;

/// <summary>
/// After an import: which programs, files and folders named by the imported settings are missing on this PC (decision M6-3). A path that does
/// not answer in time (a network share that is off) is "not reachable now", never a wait. The settings themselves are not changed.
/// The root of each network share (\\server\share) is asked once first: when it does not answer, every path under it is "not reachable now"
/// without asking again, so an offline server holds one background thread, not one per path.
/// </summary>
public sealed class SettingsPathChecker(IFileSystem fileSystem, TimeSpan? timeout = null)
{
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(3);

    public async Task<IReadOnlyList<SettingsPathProblem>> CheckAsync(IReadOnlyList<SettingsPath> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var shares = paths.Select(p => ShareRoot(p.Path)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var answers = await Task.WhenAll(shares.Select(s => AnswersAsync(s, cancellationToken))).ConfigureAwait(false);
        var offline = new HashSet<string>(shares.Where((_, i) => !answers[i]), StringComparer.OrdinalIgnoreCase);

        var checks = paths.Select(p => ShareRoot(p.Path) is { } root && offline.Contains(root)
            ? Task.FromResult<SettingsPathProblem?>(new SettingsPathProblem(p, SettingsPathState.NotReachable))
            : CheckOneAsync(p, cancellationToken)).ToList();
        var results = await Task.WhenAll(checks).ConfigureAwait(false);
        return [.. results.OfType<SettingsPathProblem>()];
    }

    /// <summary>\\server\share of a network path; null for a local path or something that is not a full path.</summary>
    private static string? ShareRoot(string path)
    {
        try
        {
            if (!path.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
            {
                return null;
            }

            var root = Path.GetPathRoot(path);
            return string.IsNullOrEmpty(root) ? null : root.TrimEnd('\\');
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private async Task<bool> AnswersAsync(string share, CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(() => _fileSystem.DirectoryExists(share), CancellationToken.None)
                .WaitAsync(_timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException)
        {
            return false;
        }
    }

    private async Task<SettingsPathProblem?> CheckOneAsync(SettingsPath path, CancellationToken cancellationToken)
    {
        if (!Path.IsPathFullyQualified(path.Path))
        {
            // A program name alone is found by Windows on its own search path: nothing to check here.
            return path.Kind == SettingsPathKind.Program ? null : new SettingsPathProblem(path, SettingsPathState.Missing);
        }

        try
        {
            var exists = await Task.Run(() => path.Kind == SettingsPathKind.Folder ? _fileSystem.DirectoryExists(path.Path) : _fileSystem.FileExists(path.Path),
                CancellationToken.None).WaitAsync(_timeout, cancellationToken).ConfigureAwait(false);
            return exists ? null : new SettingsPathProblem(path, SettingsPathState.Missing);
        }
        catch (TimeoutException)
        {
            return new SettingsPathProblem(path, SettingsPathState.NotReachable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException)
        {
            return new SettingsPathProblem(path, SettingsPathState.NotReachable);
        }
    }
}
