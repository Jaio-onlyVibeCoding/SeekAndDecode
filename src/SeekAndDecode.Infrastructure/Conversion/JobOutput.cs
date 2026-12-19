using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>
/// The output steps every job kind shares (spec/60 "Shared queue"): the write check of the folder, the temporary <c>.part</c> name, giving
/// the finished file its name (replacing only when the user chose Overwrite and Allow overwriting files is on, decision R2-3) and deleting
/// the temporary file of a failed or cancelled job. Only files the job created are ever deleted.
/// </summary>
public sealed class JobOutput
{
    /// <summary>How long a temporary file still held open (a process ending, a slow share) is tried again before it is left to the journal.</summary>
    public static readonly TimeSpan DeleteWait = TimeSpan.FromMinutes(3);

    private static readonly TimeSpan DeleteRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly IFileSystem _files;
    private readonly PartialOutputJournal _journal;
    private readonly IAppLog _log;
    private readonly Func<bool> _allowOverwrite;

    public JobOutput(IFileSystem files, PartialOutputJournal journal, IAppLog log, Func<bool> allowOverwrite)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _allowOverwrite = allowOverwrite ?? throw new ArgumentNullException(nameof(allowOverwrite));
    }

    /// <summary>Writes and deletes a small probe file: false when the folder refuses it.</summary>
    public bool CanWrite(string folder)
    {
        var probe = Path.Combine(folder, ".sad-write-check-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (_files.Create(probe))
            {
            }

            _files.DeleteFile(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>A free temporary name next to <paramref name="outputPath"/>, recorded in the journal (deleted at the next start if the app dies).</summary>
    public string ReserveTemporary(string outputPath, Func<string, bool> isReserved)
    {
        var temporary = OutputNaming.TemporaryPath(outputPath, p => _files.FileExists(p) || isReserved(p));
        _journal.Add(temporary);
        return temporary;
    }

    /// <summary>
    /// The temporary file becomes the output: replacing the old file only when the user chose Overwrite and Allow overwriting files is still on
    /// (decision R2-3), else the first free name, with a note. <paramref name="working"/> names the work for the note ("converting").
    /// </summary>
    public string Publish(string outputPath, bool mayReplaceOutput, string temporary, Func<string, bool> isReserved, List<string> notes, string working)
    {
        ArgumentNullException.ThrowIfNull(notes);
        var final = outputPath;
        var exists = _files.FileExists(final);
        var mayReplace = mayReplaceOutput && _allowOverwrite();
        if (exists && (!mayReplace || isReserved(final)))
        {
            // Overwrite never replaces a file another job of the queue still reads or writes (decision M5-4): it gets a number instead.
            final = OutputNaming.NumberedPath(final, p => _files.FileExists(p) || isReserved(p));
            var name = Path.GetFileName(outputPath);
            notes.Add(!mayReplaceOutput ? $"{name} appeared while {working}: saved as {Path.GetFileName(final)}."
                : !mayReplace ? $"{name} not replaced, Allow overwriting files was turned off: saved as {Path.GetFileName(final)}."
                : $"{name} is used by another job of the queue: saved as {Path.GetFileName(final)}.");
        }

        _files.MoveFile(temporary, final, overwrite: mayReplace && PathKey.AreEqual(final, outputPath));
        _journal.Remove(temporary);
        return final;
    }

    /// <summary>
    /// Deletes the temporary file. A process that was ended can keep it open for a moment (longer on a slow share), so a file in use is tried
    /// again until <see cref="DeleteWait"/>; after that it stays in the journal and is deleted at the next start.
    /// </summary>
    public async Task DeleteTemporaryAsync(string temporary)
    {
        var deadline = DateTime.UtcNow + DeleteWait;
        while (true)
        {
            try
            {
                if (_files.FileExists(temporary))
                {
                    _files.DeleteFile(temporary);
                }

                _journal.Remove(temporary);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= deadline)
                {
                    _log.Warn($"Could not delete the partial output {temporary}: {ex.Message}");
                    return;
                }
            }

            await Task.Delay(DeleteRetryDelay).ConfigureAwait(false);
        }
    }
}
