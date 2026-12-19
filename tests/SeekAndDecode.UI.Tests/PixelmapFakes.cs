using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Infrastructure.Pixelmap;

namespace SeekAndDecode.UI.Tests;

/// <summary>A pattern exporter in memory: files that "exist", folders that cannot be written, and an optional hold to see the busy state.</summary>
internal sealed class FakePatternExporter : IPatternExporter
{
    public HashSet<string> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Unwritable { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<(string Path, bool Overwrite, int Width, int Height)> Exports { get; } = [];

    /// <summary>The scenes written, in the same order as <see cref="Exports"/>.</summary>
    public List<PatternScene> Scenes { get; } = [];

    /// <summary>When set, an export waits for it (true = finish, false = report a failure); cancel ends it as canceled.</summary>
    public TaskCompletionSource<bool>? Hold { get; set; }

    public Task<bool> CanWriteAsync(string folder, CancellationToken cancellationToken) => Task.FromResult(!Unwritable.Contains(folder));

    public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken) => Task.FromResult(Existing.Contains(path));

    /// <summary>The same naming as the real exporter.</summary>
    public Task<string> FreeNameAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(SeekAndDecode.Core.Conversion.OutputNaming.NumberedPath(path, Existing.Contains));

    /// <summary>Every PNG written (scenes too), in the same order as <see cref="Exports"/>.</summary>
    public List<PatternPng> Pngs { get; } = [];

    public async Task<PatternExportResult> ExportAsync(PatternScene scene, string path, bool overwrite, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        return await ExportAsync(PatternPng.Of(scene), path, overwrite, progress, cancellationToken);
    }

    public async Task<PatternExportResult> ExportAsync(PatternPng png, string path, bool overwrite, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(0.4);
        if (Hold is { } hold)
        {
            using var registration = cancellationToken.Register(() => hold.TrySetCanceled());
            try
            {
                if (!await hold.Task)
                {
                    return new PatternExportResult(null, "The disk is full.", false);
                }
            }
            catch (OperationCanceledException)
            {
                return new PatternExportResult(null, null, true);
            }
        }

        Exports.Add((path, overwrite, png.Width, png.Height));
        Pngs.Add(png);
        if (png.Scene is { } scene)
        {
            Scenes.Add(scene);
        }
        Existing.Add(path);
        progress?.Report(1);
        return new PatternExportResult(path, null, false);
    }
}

/// <summary>The Display Builder dialogs with answers set by the test; every call is recorded.</summary>
internal sealed class FakePixelmapDialogs : SeekAndDecode.App.Services.IPixelmapDialogs
{
    /// <summary>The colour the colour dialog returns (null = Cancel).</summary>
    public string? Color { get; set; }

    /// <summary>The custom colours the colour dialog hands back.</summary>
    public IReadOnlyList<string> CustomColors { get; set; } = [];

    /// <summary>The path the save dialog returns (null = Cancel).</summary>
    public string? SavePath { get; set; }

    /// <summary>The image the open dialog returns (null = Cancel).</summary>
    public string? OpenPath { get; set; }

    /// <summary>The folder the folder dialog returns (null = Cancel).</summary>
    public string? Folder { get; set; }

    public List<string> Calls { get; } = [];

    /// <summary>What the save dialogs proposed: (title, suggested name, start folder).</summary>
    public List<(string Title, string Suggested, string? Folder)> Saves { get; } = [];

    /// <summary>For each save dialog: whether Windows would ask before replacing a file.</summary>
    public List<bool> AskedToReplace { get; } = [];

    public Task<(string? Color, IReadOnlyList<string> CustomColors)> PickColorAsync(string initialHex, IReadOnlyList<string> customColors)
    {
        Calls.Add("color " + initialHex);
        return Task.FromResult((Color, CustomColors));
    }

    public Task<string?> SavePngAsync(string title, string suggestedName, string? folder, bool askToReplace)
    {
        Calls.Add("save " + suggestedName);
        Saves.Add((title, suggestedName, folder));
        AskedToReplace.Add(askToReplace);
        return Task.FromResult(SavePath);
    }

    public Task<string?> OpenImageAsync(string title, string? folder)
    {
        Calls.Add("open " + title);
        return Task.FromResult(OpenPath);
    }

    public Task<string?> PickFolderAsync(string title, string? folder)
    {
        Calls.Add("folder " + title);
        return Task.FromResult(Folder);
    }
}

/// <summary>Logos in memory: a path in <see cref="Images"/> or under <see cref="PresentFolder"/> is a readable image, any other path is missing.</summary>
internal sealed class FakeLogoLoader : SeekAndDecode.App.Services.ILogoLoader
{
    public Dictionary<string, PatternImage> Images { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files here exist from the start (a 10 x 10 white image), so a host can open with them before a test fills <see cref="Images"/>.</summary>
    public const string PresentFolder = @"D:\present\";

    public Task<PatternImage?> LoadAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(Images.GetValueOrDefault(path) ?? (path.StartsWith(PresentFolder, StringComparison.OrdinalIgnoreCase) ? Solid(10, 10, PatternColor.White) : null));

    /// <summary>A solid image, for logos that must show in the preview.</summary>
    public static PatternImage Solid(int width, int height, PatternColor color)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (color.R, color.G, color.B, 255);
        }

        return new PatternImage(width, height, rgba);
    }
}
