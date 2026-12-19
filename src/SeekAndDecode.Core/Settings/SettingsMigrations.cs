using System.Text.Json.Nodes;

namespace SeekAndDecode.Core.Settings;

/// <summary>
/// Upgrades older settings documents step by step to <see cref="AppSettings.CurrentVersion"/>.
/// Step N turns a version N document into version N + 1. Version 1 is the first one, so there are no steps yet.
/// </summary>
public static class SettingsMigrations
{
    private static readonly Dictionary<int, Action<JsonObject>> _steps = new();

    /// <summary>Migrates <paramref name="document"/> in place and returns false if a step is missing.</summary>
    public static bool TryMigrate(JsonObject document, int fromVersion)
    {
        ArgumentNullException.ThrowIfNull(document);
        for (var version = fromVersion; version < AppSettings.CurrentVersion; version++)
        {
            if (!_steps.TryGetValue(version, out var step))
            {
                return false;
            }

            step(document);
            document["version"] = version + 1;
        }

        return true;
    }
}
