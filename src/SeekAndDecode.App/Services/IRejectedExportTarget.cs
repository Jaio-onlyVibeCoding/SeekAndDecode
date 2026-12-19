using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace SeekAndDecode.App.Services;

/// <summary>Where "Export rejected" saves its .csv file (spec/40): the Windows dialog and the file itself.</summary>
public interface IRejectedExportTarget
{
    /// <summary>The chosen path, null when cancelled. The dialog asks before replacing a file.</summary>
    Task<string?> PickCsvAsync(string suggestedName);

    /// <summary>Writes the whole text; fails with <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</summary>
    Task WriteAsync(string path, string text);
}

/// <summary>Avalonia storage provider of the main window, and UTF-8 with a BOM, which Excel needs to read accents in a .csv file.</summary>
public sealed class FileRejectedExportTarget : IRejectedExportTarget
{
    public async Task<string?> PickCsvAsync(string suggestedName)
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: Window window })
        {
            return null;
        }

        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the rejected files",
            SuggestedFileName = suggestedName,
            DefaultExtension = "csv",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("CSV file") { Patterns = ["*.csv"] }],
        });
        return file?.TryGetLocalPath();
    }

    /// <summary>Through a temporary file in the same folder: a share that fails half way leaves the old file as it was and no broken file (spec/70).</summary>
    public async Task WriteAsync(string path, string text)
    {
        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllTextAsync(temporary, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The first failure is the one to report
            }

            throw;
        }
    }
}
