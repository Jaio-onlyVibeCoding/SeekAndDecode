using System.Text.RegularExpressions;

namespace SeekAndDecode.Core.Tools;

/// <summary>Parses the text printed by ffmpeg / ffprobe for the startup self-check (spec/70).</summary>
public static partial class ToolOutputParser
{
    /// <summary>"ffmpeg version 9.0.2-full_build-www.gyan.dev Copyright ..." -> "9.0.2-full_build-www.gyan.dev".</summary>
    public static string? ParseVersion(string toolName, string? output)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var firstLine = output.AsSpan().TrimStart();
        var newline = firstLine.IndexOfAny('\r', '\n');
        if (newline >= 0)
        {
            firstLine = firstLine[..newline];
        }

        var match = VersionLine().Match(firstLine.ToString());
        return match.Success && string.Equals(match.Groups["tool"].Value, toolName, StringComparison.OrdinalIgnoreCase)
            ? match.Groups["version"].Value
            : null;
    }

    /// <summary>Reads `ffmpeg -h encoder=hap`: is the encoder there, and does it offer the snappy compressor (needed for chunks).</summary>
    public static HapEncoderInfo ParseHapEncoderHelp(string? output)
    {
        if (string.IsNullOrWhiteSpace(output) || !output.Contains("Encoder hap ", StringComparison.Ordinal))
        {
            return new HapEncoderInfo(false, false);
        }

        return new HapEncoderInfo(true, SnappyOption().IsMatch(output));
    }

    [GeneratedRegex(@"^(?<tool>\S+) version (?<version>\S+)")]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"^\s+snappy\s+\d+", RegexOptions.Multiline)]
    private static partial Regex SnappyOption();
}

public sealed record HapEncoderInfo(bool EncoderAvailable, bool SnappyAvailable);
