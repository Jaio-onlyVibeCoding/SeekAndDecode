using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Listing;

/// <summary>Decides from the extension whether a file is imported and as which kind (spec/30, extension lists in Settings).</summary>
public sealed class MediaTypeClassifier
{
    private readonly Dictionary<string, MediaKind> _kinds = new(StringComparer.OrdinalIgnoreCase);

    public MediaTypeClassifier(ImportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        // Order matters for an extension listed twice: video wins over audio, audio over image (e.g. a container used for both).
        AddAll(settings.ImageExtensions, MediaKind.Image);
        AddAll(settings.AudioExtensions, MediaKind.Audio);
        AddAll(settings.VideoExtensions, MediaKind.Video);
    }

    /// <summary>
    /// Start of the names of the app's own temporary files (a copy in progress "~sad-copy-1~a.mp4", a rename "~sad-rename-1~a.mp4"):
    /// never imported, so a watched folder does not list nor analyse a file the app is still writing.
    /// </summary>
    public const string AppTemporaryPrefix = "~sad-";

    /// <summary>The kind for <paramref name="fileName"/>, or null when the extension is not accepted.</summary>
    public MediaKind? Classify(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var dot = fileName.LastIndexOf('.');
        if (dot < 0 || dot == fileName.Length - 1 || fileName.IndexOf('\\', dot) >= 0)
        {
            return null;
        }

        var name = fileName[(fileName.LastIndexOf('\\') + 1)..];
        if (name.StartsWith(AppTemporaryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return _kinds.TryGetValue(fileName[(dot + 1)..], out var kind) ? kind : null;
    }

    private void AddAll(IEnumerable<string> extensions, MediaKind kind)
    {
        foreach (var extension in ImportSettings.NormalizeExtensions(extensions))
        {
            _kinds[extension] = kind;
        }
    }
}
