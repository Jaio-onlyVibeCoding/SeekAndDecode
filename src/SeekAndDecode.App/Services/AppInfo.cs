using System.Reflection;

namespace SeekAndDecode.App.Services;

public static class AppInfo
{
    /// <summary>"0.1.0" (from the project Version; build metadata after '+' is dropped).</summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var informational = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = string.IsNullOrWhiteSpace(informational) ? typeof(AppInfo).Assembly.GetName().Version?.ToString(3) : informational;
        var plus = version?.IndexOf('+', StringComparison.Ordinal) ?? -1;
        return plus > 0 ? version![..plus] : version ?? "0.0.0";
    }
}
