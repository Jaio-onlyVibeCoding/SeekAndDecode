using System.Globalization;

namespace SeekAndDecode.Core.Listing;

/// <summary>Sizes like Windows Explorer (base 1024, "KB", "MB", "GB", "TB"), English formatting (spec/30).</summary>
public static class SizeFormatter
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB"];

    /// <summary>"0 bytes", "512 bytes", "1.50 KB", "12.4 MB", "512 MB", "1.21 GB": three significant digits.</summary>
    public static string Format(long bytes)
    {
        if (bytes < 0)
        {
            bytes = 0;
        }

        if (bytes < 1024)
        {
            return bytes == 1 ? "1 byte" : $"{bytes.ToString(CultureInfo.InvariantCulture)} bytes";
        }

        double value = bytes;
        var unit = -1;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        // Truncate (like Explorer) rather than round, so 1023.9 KB never shows as "1024 KB".
        var format = value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00";
        var factor = value >= 100 ? 1 : value >= 10 ? 10 : 100;
        var truncated = Math.Floor(value * factor) / factor;
        return $"{truncated.ToString(format, CultureInfo.InvariantCulture)} {Units[unit]}";
    }

    /// <summary>Exact count for tooltips: "1,234,567 bytes".</summary>
    public static string FormatExact(long bytes) =>
        $"{Math.Max(0, bytes).ToString("N0", CultureInfo.InvariantCulture)} {(bytes == 1 ? "byte" : "bytes")}";

    /// <summary>Status-bar summary: "1,234 files - 12.4 GB" (and " - 37 checked - 1.80 GB" when any file is checked).</summary>
    public static string Summary(int fileCount, long totalBytes, int checkedCount, long checkedBytes)
    {
        var text = $"{Count(fileCount, "file", "files")} - {Format(totalBytes)}";
        return checkedCount > 0
            ? $"{text} - {checkedCount.ToString("N0", CultureInfo.InvariantCulture)} checked - {Format(checkedBytes)}"
            : text;
    }

    public static string Count(int count, string singular, string plural) =>
        $"{count.ToString("N0", CultureInfo.InvariantCulture)} {(count == 1 ? singular : plural)}";
}
