using System.Buffers;
using System.Net;

namespace SeekAndDecode.Core.Paths;

/// <summary>Outcome of parsing a typed or pasted path.</summary>
public sealed record ParsedPath(string? Path, string? Error)
{
    public bool IsValid => Path is not null;

    /// <summary>True for <c>\\server\share\...</c> paths.</summary>
    public bool IsUnc => Path?.StartsWith(@"\\", StringComparison.Ordinal) == true;

    /// <summary>For UNC paths, the server (name or IP), else null.</summary>
    public string? Server => IsUnc ? Path![2..].Split('\\')[0] : null;

    internal static ParsedPath Ok(string path) => new(path, null);

    internal static ParsedPath Fail(string error) => new(null, error);
}

/// <summary>
/// Turns what the user types or pastes into File > Import path... into a normal absolute Windows path (spec/30). Pure string logic, no I/O.
/// Accepted: <c>\\server\share\x</c>, <c>server\share</c> and <c>10.0.10.100\share</c> (leading backslashes missing), <c>//server/share</c>,
/// <c>smb://server/share</c>, <c>file:</c> URIs, drive paths (<c>D:\x</c>, <c>D:</c>), surrounding quotes, <c>\\?\</c> prefixes.
/// </summary>
public static class ImportPathParser
{
    private static readonly SearchValues<char> InvalidChars = SearchValues.Create("<>|\"?*");

    public static ParsedPath Parse(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length >= 2 && ((text[0] == '"' && text[^1] == '"') || (text[0] == '\'' && text[^1] == '\'')))
        {
            text = text[1..^1].Trim();
        }

        if (text.Length == 0)
        {
            return ParsedPath.Fail("Type or paste a folder or file path.");
        }

        if (TryStripScheme(text, out var withoutScheme, out var schemeError))
        {
            if (schemeError is not null)
            {
                return ParsedPath.Fail(schemeError);
            }

            text = withoutScheme!;
        }

        text = text.Replace('/', '\\');
        text = StripLongPathPrefix(text);

        if (text.Length >= 2 && char.IsAsciiLetter(text[0]) && text[1] == ':')
        {
            return ParseDrivePath(text);
        }

        // Leading backslashes are optional: "10.0.10.100\share", "\server\share" and "\\server\share" all mean the same share.
        return ParseUncPath(text.TrimStart('\\'));
    }

    private static bool TryStripScheme(string text, out string? rest, out string? error)
    {
        rest = null;
        error = null;
        if (text.StartsWith("smb://", StringComparison.OrdinalIgnoreCase))
        {
            rest = @"\\" + Unescape(text["smb://".Length..]);
            return true;
        }

        if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsFile)
            {
                error = "This file: link is not a valid path.";
                return true;
            }

            rest = uri.IsUnc ? @"\\" + uri.Host + Uri.UnescapeDataString(uri.AbsolutePath) : uri.LocalPath;
            return true;
        }

        if (text.Contains("://", StringComparison.Ordinal))
        {
            error = "Only Windows paths and shared folders are supported (not web addresses).";
            return true;
        }

        return false;
    }

    private static string Unescape(string text)
    {
        try
        {
            return Uri.UnescapeDataString(text);
        }
        catch (UriFormatException)
        {
            return text;
        }
    }

    private static string StripLongPathPrefix(string text)
    {
        if (text.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + text[@"\\?\UNC\".Length..];
        }

        if (text.StartsWith(@"\\?\", StringComparison.Ordinal) || text.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return text[4..];
        }

        return text;
    }

    private static ParsedPath ParseDrivePath(string text)
    {
        var drive = char.ToUpperInvariant(text[0]) + ":";
        var rest = text[2..];
        if (rest.Length > 0 && rest[0] != '\\')
        {
            return ParsedPath.Fail($"\"{text}\" is relative to the current folder of drive {drive}; type the full path, e.g. {drive}\\{rest}.");
        }

        if (!TryNormalizeSegments(rest.Split('\\', StringSplitOptions.RemoveEmptyEntries), out var segments, out var error))
        {
            return ParsedPath.Fail(error!);
        }

        return ParsedPath.Ok(drive + "\\" + string.Join('\\', segments));
    }

    private static ParsedPath ParseUncPath(string text)
    {
        var parts = text.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return ParsedPath.Fail("Type or paste a folder or file path.");
        }

        var server = parts[0];
        if (!IsValidServer(server))
        {
            return ParsedPath.Fail($"\"{server}\" is not a valid computer name or IP address.");
        }

        if (parts.Length == 1)
        {
            return ParsedPath.Fail($"Add the shared folder name, e.g. \\\\{server}\\share.");
        }

        if (!TryNormalizeSegments(parts[1..], out var segments, out var error))
        {
            return ParsedPath.Fail(error!);
        }

        if (segments.Count == 0)
        {
            return ParsedPath.Fail($"Add the shared folder name, e.g. \\\\{server}\\share.");
        }

        return ParsedPath.Ok(@"\\" + server + "\\" + string.Join('\\', segments));
    }

    private static bool TryNormalizeSegments(IEnumerable<string> parts, out List<string> segments, out string? error)
    {
        segments = [];
        error = null;
        foreach (var raw in parts)
        {
            if (raw == ".")
            {
                continue;
            }

            if (raw == "..")
            {
                if (segments.Count > 0)
                {
                    segments.RemoveAt(segments.Count - 1);
                }

                continue;
            }

            if (raw.IndexOfAny(InvalidChars) >= 0 || raw.Contains(':', StringComparison.Ordinal) || raw.Any(char.IsControl))
            {
                error = $"\"{raw}\" contains characters that Windows does not allow in a path (< > | \" ? * :).";
                return false;
            }

            segments.Add(raw);
        }

        return true;
    }

    /// <summary>
    /// The server name or IP from what the user typed in Settings > Network shares: "10.0.10.100", "\\10.0.10.100",
    /// "\\10.0.10.100\share\folder" or "nas.local" all give the bare server. Null with <paramref name="error"/> when invalid.
    /// </summary>
    public static string? ParseServer(string? input, out string? error)
    {
        var text = (input ?? "").Trim().Trim('"').Replace('/', '\\').TrimStart('\\');
        if (text.StartsWith("smb:", StringComparison.OrdinalIgnoreCase))
        {
            text = text[4..].TrimStart('\\');
        }

        var server = text.Split('\\', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (server.Length == 0)
        {
            error = "Type the server name or IP address, e.g. 10.0.10.100.";
            return null;
        }

        if (!IsValidServer(server))
        {
            error = $"\"{server}\" is not a valid computer name or IP address.";
            return null;
        }

        error = null;
        return server;
    }

    private static bool IsValidServer(string server)
    {
        if (IPAddress.TryParse(server, out _) && server.Count(c => c == '.') == 3)
        {
            return true;
        }

        if (server.All(c => char.IsAsciiDigit(c) || c == '.'))
        {
            return false; // looks like an IP address but is not a complete IPv4 address (e.g. "10.0.10")
        }

        if (server.Length is 0 or > 253 || server.StartsWith('.') || server.EndsWith('.') || server.StartsWith('-'))
        {
            return false;
        }

        return server.All(c => char.IsLetterOrDigit(c) || c is '-' or '.' or '_' or '$' or '@');
    }
}
