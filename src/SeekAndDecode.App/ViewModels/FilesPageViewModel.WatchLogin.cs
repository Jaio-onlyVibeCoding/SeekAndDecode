using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// A watched folder on a share that asks for a login or refuses a permission opens the standard Windows login prompt (requests 9),
/// once for each share while it stays refused: a cancelled prompt does not come back at every reading, Refresh asks again. After a
/// login every watched folder of that share is read again at once.
/// </summary>
public partial class FilesPageViewModel
{
    /// <summary>Normalised share roots already asked while their folders stay refused.</summary>
    private readonly HashSet<string> _watchLoginAsked = new(StringComparer.OrdinalIgnoreCase);

    private void AskWatchLogin(string share)
    {
        var key = PathKey.Normalize(share);
        if (!_watchLoginAsked.Add(key))
        {
            return;
        }

        var task = AskWatchLoginAsync(share, key);
        _watchReads.Add(task);
        _ = task.ContinueWith(t => _watchReads.Remove(t), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private async Task AskWatchLoginAsync(string share, string key)
    {
        _log.Info($"Watch folders: {share} asks for a login, the Windows login prompt opens.");
        var result = await _services.Network.PromptLoginAsync(share).ConfigureAwait(true);
        var rows = WatchFolders.Where(r => UnderShare(key, r.Path)).ToList();
        if (result.Cancelled)
        {
            _log.Info($"Watch folders: the login to {share} was cancelled; Refresh asks again.");
            return;
        }

        if (!result.Success)
        {
            _log.Warn($"Watch folders: the login to {share} failed: {result.Message}");
            foreach (var row in rows)
            {
                row.Problem = $"The login to {share} failed: {result.Message}";
            }

            return;
        }

        foreach (var row in rows)
        {
            ReadWatchFolder(row);
        }
    }

    /// <summary>
    /// The user asks with Refresh, or every watched folder of the share can be read again: a later refusal opens the prompt again. One
    /// folder that can be read while another of the same share stays refused (a permission of that folder) asks nothing more.
    /// </summary>
    private void ForgetWatchLogin(WatchFolderViewModel row, bool refresh = false)
    {
        if (_watchLoginAsked.Count > 0)
        {
            _watchLoginAsked.RemoveWhere(k => UnderShare(k, row.Path)
                && (refresh || !WatchFolders.Any(r => r != row && r.IsUnreachable && UnderShare(k, r.Path))));
        }
    }

    private static bool UnderShare(string shareKey, string path) => MediaList.IsSameOrAncestor(shareKey, PathKey.Normalize(path));
}
