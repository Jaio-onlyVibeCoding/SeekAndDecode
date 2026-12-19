namespace SeekAndDecode.App.Services;

/// <summary>
/// Where the Import files / Import folder / Watch folders windows open (user report 2026-11-16, a test server). Without a start folder Windows
/// reopens the last folder used, and when that is a share whose server is off or whose name does not answer, its window hangs and the
/// app with it. So the app always gives one: the last folder chosen in this session when it answers within a short time (checked in the
/// background), otherwise Documents.
/// </summary>
public sealed class PickerStartFolder
{
    private readonly Func<string, bool> _folderExists;
    private readonly TimeSpan _timeout;
    private string? _last;

    public PickerStartFolder(Func<string, bool>? folderExists = null, TimeSpan? timeout = null)
    {
        _folderExists = folderExists ?? Directory.Exists;
        _timeout = timeout ?? TimeSpan.FromSeconds(2);
    }

    /// <summary>Used when there is no last folder or it does not answer.</summary>
    public string Fallback { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>The folder of the first chosen item (a folder itself, or the folder of a file).</summary>
    public void Remember(string? folder)
    {
        if (!string.IsNullOrWhiteSpace(folder))
        {
            _last = folder;
        }
    }

    /// <summary>The start folder: never waits longer than the timeout, never on a folder that did not answer.</summary>
    public async Task<string> ChooseAsync()
    {
        if (_last is not { } last)
        {
            return Fallback;
        }

        var check = Task.Run(() =>
        {
            try
            {
                return _folderExists(last);
            }
#pragma warning disable CA1031 // A folder that cannot be checked is simply not used as the start
            catch (Exception)
#pragma warning restore CA1031
            {
                return false;
            }
        });
        var first = await Task.WhenAny(check, Task.Delay(_timeout)).ConfigureAwait(true);
        return first == check && await check.ConfigureAwait(true) ? last : Fallback;
    }
}
