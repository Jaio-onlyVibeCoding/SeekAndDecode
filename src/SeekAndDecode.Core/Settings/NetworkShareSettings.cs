using System.Text.Json.Serialization;
using SeekAndDecode.Core.Collections;

namespace SeekAndDecode.Core.Settings;

/// <summary>
/// Servers with saved credentials (spec/30 "Network folders"). Only server and user name live here: the password is stored
/// in Windows Credential Manager and NEVER in the settings file or in exported settings.
/// </summary>
public sealed record NetworkShareSettings
{
    public const double DefaultAnalysisTimeoutSeconds = 30;

    public const double MaxAnalysisTimeoutSeconds = 50;

    public EquatableArray<NetworkShareEntry> Servers { get; init; }

    /// <summary>Off: files on network disks get the normal analysis timeout.</summary>
    public bool ForceAnalysisTimeout { get; init; }

    /// <summary>From 0 to 50 in steps of 0.5; 0 means files on network disks are not analysed. Always the default while the option is off.</summary>
    public double AnalysisTimeoutSeconds { get; init; } = DefaultAnalysisTimeoutSeconds;

    /// <summary>The timeout forced on network disks, zero to not analyse them, null when the option is off.</summary>
    [JsonIgnore]
    public TimeSpan? ForcedAnalysisTimeout => ForceAnalysisTimeout ? TimeSpan.FromSeconds(AnalysisTimeoutSeconds) : null;

    /// <summary>Inside the range and on a step of 0.5.</summary>
    public static double NormalizeAnalysisTimeout(double seconds) => double.IsFinite(seconds)
        ? Math.Round(Math.Clamp(seconds, 0, MaxAnalysisTimeoutSeconds) * 2, MidpointRounding.AwayFromZero) / 2
        : DefaultAnalysisTimeoutSeconds;
}

/// <summary>A server (name or IP address, without backslashes) and the user name used to log in.</summary>
public sealed record NetworkShareEntry(string Server, string UserName);
