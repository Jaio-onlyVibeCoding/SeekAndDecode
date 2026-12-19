using System.Text.Json;
using System.Text.Json.Serialization;

namespace SeekAndDecode.Core.Tools;

/// <summary>
/// Describes the ffmpeg package embedded in the exe (written by scripts/build.ps1): version and SHA-256 of every file.
/// The extraction folder name is derived from it, so a different package always lands in a new folder (spec/10).
/// </summary>
public sealed record ToolPayloadManifest
{
    public required string Version { get; init; }

    public required string Build { get; init; }

    public required IReadOnlyList<ToolPayloadFile> Files { get; init; }

    /// <summary>Folder name under %LOCALAPPDATA%\SeekAndDecode\bin, e.g. "9.0.2-full-shared-1a2b3c4d".</summary>
    public string FolderName
    {
        get
        {
            var hashes = string.Join('|', Files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Select(f => f.Sha256.ToUpperInvariant()));
            var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hashes)));
            return $"{Sanitize(Version)}-{Sanitize(Build)}-{digest[..8].ToLowerInvariant()}";
        }
    }

    public static ToolPayloadManifest? TryParse(string? json, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "The manifest is empty.";
            return null;
        }

        try
        {
            var manifest = JsonSerializer.Deserialize(json, ToolPayloadJsonContext.Default.ToolPayloadManifest);
            error = manifest is null ? "The manifest is empty." : Validate(manifest);
            return error is null ? manifest : null;
        }
        catch (JsonException ex)
        {
            error = $"Invalid manifest: {ex.Message}";
            return null;
        }
    }

    private static string? Validate(ToolPayloadManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.Version) || string.IsNullOrWhiteSpace(manifest.Build))
        {
            return "The manifest has no version.";
        }

        if (manifest.Files is null || manifest.Files.Count == 0)
        {
            return "The manifest lists no files.";
        }

        foreach (var file in manifest.Files)
        {
            if (!IsSafeRelativePath(file.Path))
            {
                return $"Unsafe file name in manifest: '{file.Path}'.";
            }

            if (file.Sha256 is null || file.Sha256.Length != 64 || !file.Sha256.All(Uri.IsHexDigit) || file.Size < 0)
            {
                return $"Invalid hash or size for '{file.Path}'.";
            }
        }

        foreach (var required in new[] { "ffmpeg.exe", "ffprobe.exe" })
        {
            if (!manifest.Files.Any(f => string.Equals(f.Path, required, StringComparison.OrdinalIgnoreCase)))
            {
                return $"The manifest does not contain {required}.";
            }
        }

        return manifest.Files.Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() == manifest.Files.Count
            ? null
            : "The manifest lists a file twice.";
    }

    /// <summary>A path inside the package, with forward slashes as in a zip: every part a plain name, so no "..", no root and no drive letters.</summary>
    public static bool IsSafeRelativePath(string? path) =>
        !string.IsNullOrEmpty(path) && path.Split('/').All(IsSafeName);

    private static bool IsSafeName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0
        && name is not ("." or "..")
        && name.Trim() == name
        && !name.EndsWith('.');

    private static string Sanitize(string value) =>
        new(value.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '-').ToArray());
}

public sealed record ToolPayloadFile(string Path, long Size, string Sha256);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ToolPayloadManifest))]
internal sealed partial class ToolPayloadJsonContext : JsonSerializerContext;
